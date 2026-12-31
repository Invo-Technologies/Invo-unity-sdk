using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using InvoSDK.UI;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace InvoSDK.Tests
{
    /// <summary>
    /// One sale is never charged twice, and never locks the player out. Runs in Play Mode against a
    /// stand-in game server on this computer.
    /// </summary>
    public partial class InvoItemSalesTests
    {
        private const string Email = "Player+Test@Example.com ";
        private static readonly InvoSDKItem Potion = new InvoSDKItem { itemId = "potion", itemName = "Potion", priceUSD = 5f };
        private static readonly InvoSDKItem Sword = new InvoSDKItem { itemId = "sword", itemName = "Sword", priceUSD = 50f };

        /// <summary>One charge per request ID, like INVO. Next replaces the next purchase answer.</summary>
        private sealed class StandIn
        {
            public readonly Dictionary<string, string> Orders = new Dictionary<string, string>(); // ID -> status
            public readonly List<JObject> Sent = new List<JObject>();
            public Func<string, (int, string)> Next;     // instead of an answer, without a charge
            public bool ChargeThenLose;                  // charges, then hangs up
            public (int, string)? OrderAnswer;           // instead of the state
            public (int, string) OpenSales = (404, "{}");
            public ManualResetEventSlim Hold;            // the answer waits for this
            private readonly HttpListener listener = new HttpListener();

            public StandIn(int port)
            {
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                _ = Task.Run(Loop);
            }

            public void Stop() => listener.Close();

            private void Loop()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext context;
                    try { context = listener.GetContext(); } catch (Exception) { return; }
                    (int status, string text)? answer;
                    lock (this) answer = Answer(context.Request);
                    Hold?.Wait(10000);
                    try
                    {
                        if (answer == null) { context.Response.Abort(); continue; }
                        context.Response.StatusCode = answer.Value.status;
                        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(answer.Value.text);
                        context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                        context.Response.Close();
                    }
                    catch (Exception) { /* the game hung up */ }
                }
            }

            private (int, string)? Answer(HttpListenerRequest request)
            {
                string path = request.Url.AbsolutePath;
                if (path.EndsWith("/open-sales")) return OpenSales;
                if (path.EndsWith("/order-details"))
                {
                    if (OrderAnswer != null) return OrderAnswer;
                    string known = Orders.TryGetValue(request.QueryString["client_request_id"], out string status) ? status : null;
                    return (200, "{\"state\":\"" + (known == "completed" ? "sold" : known == null || known == "processing" ? "unsure" : "over") + "\"}");
                }
                if (!path.EndsWith("/purchase-item")) return (404, "{}");

                JObject body;
                using (var reader = new StreamReader(request.InputStream)) body = JObject.Parse(reader.ReadToEnd());
                Sent.Add(body);
                string id = (string)body["client_request_id"];
                if (Next != null) { var next = Next; Next = null; return next(id); }
                if (Orders.TryGetValue(id, out string original))
                    return (409, "{\"error_code\":\"DUPLICATE_REQUEST\",\"message\":\"x\",\"original_status\":\"" + original + "\"}");
                Orders[id] = "completed";
                if (ChargeThenLose) { ChargeThenLose = false; return null; }
                return (200, "{\"status\":\"success\",\"order_id\":\"ORD_1\",\"new_balance\":\"95.00\"}");
            }
        }

        private StandIn invo;
        private InvoSDKConfig config;
        private readonly List<GameObject> made = new List<GameObject>();

        [SetUp]
        public void Before()
        {
#if UNITY_EDITOR && UNITY_2022_1_OR_NEWER
            UnityEditor.PlayerSettings.insecureHttpOption = UnityEditor.InsecureHttpOption.AlwaysAllowed;
#endif
            foreach (string file in SaleFiles) File.Delete(file);
            Restart();
            if (APIManager.Instance == null) new GameObject("InvoAPI").AddComponent<APIManager>();
            config = ScriptableObject.CreateInstance<InvoSDKConfig>();
            config.sandboxGameId = "42";
            config.gameServerUrl = "http://127.0.0.1:3987";
            typeof(APIManager).GetField("config", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(APIManager.Instance, config);
            APIManager.Instance.SetActivePlayer(Email, "Player");
            invo = new StandIn(3987);
        }

        [TearDown]
        public void After()
        {
            invo.Stop();
            foreach (GameObject go in made) UnityEngine.Object.Destroy(go);
            made.Clear();
            foreach (string file in SaleFiles) File.Delete(file);
        }

        private static string[] SaleFiles => Directory.GetFiles(Application.persistentDataPath, "invo-sale-*");

        /// <summary>What a new start of the game forgets.</summary>
        private static void Restart() =>
            typeof(InvoItemSales).GetMethod("ResetSession", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);

        private static IEnumerator Wait(Func<bool> done)
        {
            float end = Time.realtimeSinceStartup + 15f;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "took too long"); yield return null; }
        }

        private static InvoSaleOutcome last;

        private static IEnumerator Run(Task<InvoSaleOutcome> task, InvoSaleResult expected)
        {
            yield return Wait(() => task.IsCompleted);
            last = task.Result;
            Assert.AreEqual(expected, last.Result);
        }

        private static IEnumerator Buy(InvoSDKItem item, InvoSaleResult expected, int quantity = 1) =>
            Run(InvoItemSales.BuyAsync(item, quantity, InvoItemSales.Pending(item.itemId)), expected);

        private static IEnumerator Check(InvoSDKItem item, InvoSaleResult expected) =>
            Run(InvoItemSales.CheckAsync(item.itemId), expected);

        private int Charges => invo.Orders.Count;

        // ---- The panel ----

        private sealed class Screen
        {
            public ItemPurchaseConfirmPanel Panel;
            public Button Confirm;
            public TMP_Text Label, Price, Warning;
        }

        private Screen NewScreen()
        {
            var root = new GameObject("Canvas", typeof(Canvas));
            made.Add(root);
            var go = new GameObject("Panel", typeof(RectTransform));
            go.transform.SetParent(root.transform, false);
            var screen = new Screen { Panel = go.AddComponent<ItemPurchaseConfirmPanel>() };
            T Part<T>(string field) where T : Component
            {
                var part = new GameObject(field, typeof(RectTransform)).AddComponent<T>();
                part.transform.SetParent(go.transform, false);
                typeof(ItemPurchaseConfirmPanel).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(screen.Panel, part);
                return part;
            }
            screen.Confirm = Part<Button>("confirmButton");
            screen.Label = Part<TextMeshProUGUI>("confirmButtonText");
            screen.Price = Part<TextMeshProUGUI>("priceText");
            screen.Warning = Part<TextMeshProUGUI>("warningText");
            return screen;
        }

        private static IEnumerator Open(Screen screen, InvoSDKItem item)
        {
            screen.Panel.Setup(item);
            screen.Panel.gameObject.SetActive(true);
            yield return Wait(() => screen.Confirm.interactable || screen.Label.text == "Purchase Complete");
        }

        private static IEnumerator Tap(Screen screen)
        {
            screen.Confirm.onClick.Invoke();
            yield return Wait(() => screen.Label.text != "Processing...");
        }

        [UnityTest]
        public IEnumerator Panel_LostAnswer_ScreenClosedAndOpenedAgain_OneCharge()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            Screen screen = NewScreen();
            yield return Open(screen, Potion);
            invo.ChargeThenLose = true;
            yield return Tap(screen);
            StringAssert.Contains("won't be charged twice", screen.Warning.text);

            invo.OrderAnswer = (503, "{}"); // still no clear answer
            screen.Panel.gameObject.SetActive(false);
            yield return Open(screen, Potion);
            Assert.AreEqual(1, invo.Sent.Count, "opening the screen sends nothing");
            yield return Tap(screen);
            Assert.AreEqual("Purchase Complete", screen.Label.text);
            Assert.AreEqual(1, Charges);

            // The next purchase on the same screen is a new one.
            screen.Panel.gameObject.SetActive(false);
            yield return Open(screen, Potion);
            yield return Tap(screen);
            Assert.AreEqual("Purchase Complete", screen.Label.text);
            Assert.AreEqual(2, Charges);
        }

        [UnityTest]
        public IEnumerator Panel_EarlierSaleSold_AQuickTapIsNotASecondSale()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            Screen screen = NewScreen();
            yield return Open(screen, Potion);
            invo.ChargeThenLose = true;
            yield return Tap(screen);
            screen.Panel.gameObject.SetActive(false);
            yield return Open(screen, Potion); // the check says sold
            Assert.AreEqual("Purchase Complete", screen.Label.text);
            Assert.IsFalse(screen.Confirm.interactable);
            StringAssert.Contains("open this item again", screen.Warning.text);
            yield return Tap(screen);
            Assert.AreEqual(1, invo.Sent.Count);
            Assert.AreEqual(1, Charges);

            screen.Panel.gameObject.SetActive(false);
            yield return Open(screen, Potion);
            Assert.IsTrue(screen.Confirm.interactable);
            yield return Tap(screen);
            Assert.AreEqual(2, Charges, "opened again: a new purchase");
        }

        [UnityTest]
        public IEnumerator Panel_SoldWhileClosed_IsToldAtTheNextOpening()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            foreach (string when in new[] { "asking", "sending", "gone" })
            {
                int before = Charges;
                Screen screen = NewScreen();
                yield return Open(screen, Potion);
                if (when == "asking")
                {
                    invo.ChargeThenLose = true;
                    yield return Tap(screen);
                }
                using (var hold = new ManualResetEventSlim())
                {
                    invo.Hold = hold;
                    if (when == "asking") screen.Panel.Setup(Potion);
                    else screen.Confirm.onClick.Invoke();
                    yield return Wait(() => Charges == before + 1);
                    yield return null;
                    if (when == "gone") UnityEngine.Object.Destroy(screen.Panel.gameObject);
                    else screen.Panel.gameObject.SetActive(false);
                    yield return null;
                    invo.Hold = null;
                    hold.Set();
                    yield return Wait(() => SaleFiles.Length == 0);
                    yield return null;
                    yield return null;
                }
                if (when == "gone") screen = NewScreen();
                yield return Open(screen, Potion);
                Assert.AreEqual("Purchase Complete", screen.Label.text, when);
                yield return Tap(screen);
                Assert.AreEqual(before + 1, Charges, when);
                yield return Open(screen, Potion);
                Assert.AreEqual("Purchase", screen.Label.text, when);
                Assert.IsTrue(screen.Confirm.interactable);
            }
        }

        [UnityTest]
        public IEnumerator Panel_LostAnswer_GameStartedAgain_PriceChanged_ShowsAndSendsTheSavedSale()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            Screen screen = NewScreen();
            yield return Open(screen, Potion);
            invo.ChargeThenLose = true;
            yield return Tap(screen);
            UnityEngine.Object.Destroy(screen.Panel.gameObject);
            Restart();

            var dearer = new InvoSDKItem { itemId = "potion", itemName = "Potion", priceUSD = 7f };
            invo.OrderAnswer = (503, "{}");
            screen = NewScreen();
            yield return Open(screen, dearer);
            StringAssert.StartsWith("5", screen.Price.text);
            yield return Tap(screen);
            Assert.AreEqual("Purchase Complete", screen.Label.text);
            Assert.AreEqual(1, Charges);
            Assert.AreEqual("5.00", (string)invo.Sent.Last()["unit_price"]);
        }

        [UnityTest]
        public IEnumerator Panel_ClosedWhileSending_ALaterTapDoesNotBuyAgain()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            Screen screen = NewScreen();
            yield return Open(screen, Potion);
            invo.Next = id => { System.Threading.Thread.Sleep(500); invo.Orders[id] = "completed"; return (200, "{\"status\":\"success\",\"order_id\":\"ORD_1\"}"); };
            screen.Confirm.onClick.Invoke();
            screen.Panel.gameObject.SetActive(false);
            yield return Open(screen, Potion);
            StringAssert.Contains("won't be charged twice", screen.Warning.text);
            yield return Wait(() => SaleFiles.Length == 0);
            yield return Tap(screen);
            Assert.AreEqual("Purchase Complete", screen.Label.text);
            Assert.AreEqual(1, invo.Sent.Count);
        }

        [UnityTest]
        public IEnumerator Panel_ShowsWhyItDidNotSell()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            foreach (var (status, body, label, warning) in new[]
            {
                (400, "{\"message\":\"x\",\"required_amount\":\"5.00\"}", "Purchase", "enough balance"),
                (409, "{\"error_code\":\"IDEMPOTENCY_IN_PROGRESS\",\"message\":\"x\"}", "Try Again", "charged twice"),
                (400, "{\"error_code\":\"ALREADY_OWNED\",\"message\":\"x\"}", "Purchase", "already have"),
            })
            {
                foreach (string file in SaleFiles) File.Delete(file);
                Screen screen = NewScreen();
                yield return Open(screen, Potion);
                invo.Next = _ => (status, body);
                yield return Tap(screen);
                Assert.AreEqual(label, screen.Label.text, body);
                StringAssert.Contains(warning, screen.Warning.text);
            }
            Assert.AreEqual(0, Charges);
        }

        // ---- The rules ----

        [UnityTest]
        public IEnumerator TwoItemsPending_NeitherLendsItsId()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            invo.ChargeThenLose = true;
            yield return Buy(Potion, InvoSaleResult.Checking);
            invo.ChargeThenLose = true;
            yield return Buy(Sword, InvoSaleResult.Checking);
            Assert.AreEqual(2, SaleFiles.Length);
            Restart();
            yield return Buy(Potion, InvoSaleResult.Sold);
            yield return Buy(Sword, InvoSaleResult.Sold);
            Assert.AreEqual(2, Charges);
            Assert.AreEqual(0, SaleFiles.Length);
        }

        [UnityTest]
        public IEnumerator NothingIsSentAgainByItself()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            yield return Buy(Potion, InvoSaleResult.Sold); // leaves a connection open to use again
            invo.ChargeThenLose = true;
            yield return Buy(Potion, InvoSaleResult.Checking);
            yield return new WaitForSecondsRealtime(2f);
            Assert.AreEqual(2, invo.Sent.Count, "after no answer");
            invo.OrderAnswer = (503, "{}");
            foreach (int status in new[] { 500, 503, 429 })
            {
                int before = invo.Sent.Count;
                invo.Next = _ => (status, "{}");
                yield return Buy(Potion, InvoSaleResult.Checking);
                yield return new WaitForSecondsRealtime(1f);
                Assert.AreEqual(before + 1, invo.Sent.Count, $"after {status}");
            }
        }

        [UnityTest]
        public IEnumerator EveryStatus()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            foreach (var (status, result) in new[]
            {
                ("completed", InvoSaleResult.Sold), ("refunded", InvoSaleResult.Undone), ("cancelled", InvoSaleResult.Undone),
                ("failed", InvoSaleResult.Undone), ("processing", InvoSaleResult.Checking), ("made_up", InvoSaleResult.Checking),
            })
            {
                invo.OrderAnswer = (200, "{\"order\":{\"status\":\"" + status + "\"}}"); // a server that passes INVO's answer on
                invo.ChargeThenLose = true;
                yield return Buy(Potion, InvoSaleResult.Checking);
                string id = last.Pending.ClientRequestId;
                invo.Orders[id] = status;
                yield return Buy(Potion, result);
                Assert.AreEqual(id, (string)invo.Sent.Last()["client_request_id"]);
                Assert.AreEqual(result == InvoSaleResult.Checking ? 1 : 0, SaleFiles.Length, status);
                yield return Check(Potion, result == InvoSaleResult.Checking ? result : InvoSaleResult.NothingPending);
                foreach (string file in SaleFiles) File.Delete(file);
            }

            // A 409 without a status or a code: ask.
            invo.OrderAnswer = null;
            foreach (string body in new[] { "{\"error_code\":\"DUPLICATE_REQUEST\"}", "{}" })
            {
                invo.ChargeThenLose = true;
                yield return Buy(Potion, InvoSaleResult.Checking);
                invo.Next = _ => (409, body);
                yield return Buy(Potion, InvoSaleResult.Sold);
            }
        }

        [UnityTest]
        public IEnumerator AnswersThatAreNotClear_KeepTheSale()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            foreach (var (status, body) in new[]
            {
                (200, ""), (200, "<html></html>"), (200, "{\"status\":\"success\"}"), (200, "{\"status\":\"pending\",\"order_id\":\"x\"}"),
                (500, "{}"), (502, "<html></html>"), (408, "{}"), (404, "<html></html>"),
                (409, "{\"error_code\":\"IDEMPOTENCY_IN_PROGRESS\",\"message\":\"x\"}"),
            })
            {
                int before = Charges;
                invo.Next = id => { invo.Orders[id] = "completed"; return (status, body); };
                yield return Buy(Potion, InvoSaleResult.Checking);
                Restart();
                yield return Buy(Potion, InvoSaleResult.Sold);
                Assert.AreEqual(before + 1, Charges, $"{status} {body}");
            }
        }

        [UnityTest]
        public IEnumerator Refusals()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            // A first try with a clear no is over. After 401, 403 and 429 the same sale can go on.
            foreach (var (status, kept) in new[] { (400, false), (404, false), (409, false), (401, true), (403, true), (429, true) })
            {
                invo.Next = _ => (status, "{\"error_code\":\"SOME_REASON\",\"message\":\"x\"}");
                yield return Buy(Potion, InvoSaleResult.Refused);
                Assert.AreEqual("SOME_REASON", last.Error.ErrorCode);
                Assert.AreEqual(kept, last.Pending != null && !last.Pending.Unsure, $"{status}");
                Assert.AreEqual(kept ? 1 : 0, SaleFiles.Length);
                foreach (string file in SaleFiles) File.Delete(file);
            }

            // After a lost answer, two refusals change nothing.
            invo.ChargeThenLose = true;
            yield return Buy(Potion, InvoSaleResult.Checking);
            invo.OrderAnswer = (404, "{\"message\":\"Order not found\"}"); // never a reason for the game to give up
            for (int i = 0; i < 2; i++)
            {
                invo.Next = _ => (400, "{\"error_code\":\"PRICE_CHANGED\",\"message\":\"x\"}");
                yield return Buy(Potion, InvoSaleResult.Checking);
            }
            invo.Next = _ => (429, "{\"error\":\"insufficient_balance_blocked\",\"message\":\"x\"}");
            yield return Buy(Potion, InvoSaleResult.Checking);
            yield return Buy(Potion, InvoSaleResult.Sold);
            Assert.AreEqual(1, Charges);

            // Too few coins for 5 ends the sale, also after a lost answer. Then 1 is a new sale.
            invo.Next = _ => (500, "{}");
            yield return Buy(Potion, InvoSaleResult.Checking, 5);
            invo.Next = _ => (400, "{\"message\":\"x\",\"required_amount\":\"25.00\"}");
            yield return Buy(Potion, InvoSaleResult.NotEnoughBalance);
            Assert.AreEqual(5, (int)invo.Sent.Last()["item_quantity"]);
            yield return Buy(Potion, InvoSaleResult.Sold);
            Assert.AreEqual(1, (int)invo.Sent.Last()["item_quantity"]);
        }

        [UnityTest]
        public IEnumerator NeverSold_OnlyWhenTheServerSaysSo()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            invo.Next = _ => (500, "{}");
            yield return Buy(Potion, InvoSaleResult.Checking);
            invo.OrderAnswer = (404, "{\"message\":\"Order not found\"}");
            yield return Check(Potion, InvoSaleResult.Checking);
            invo.OrderAnswer = (200, "{\"state\":\"not_sold\"}");
            yield return Check(Potion, InvoSaleResult.NeverSold);
            Assert.AreEqual(1, invo.Sent.Count, "asking sends no purchase");
            yield return Check(Potion, InvoSaleResult.NothingPending);
        }

        [UnityTest]
        public IEnumerator OpenSaleOnAnotherDevice_IsTakenOver()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            invo.Next = _ => (502, "{}"); // the first SALE_OPEN got lost, so this sale is unsure
            yield return Buy(Potion, InvoSaleResult.Checking);
            invo.Orders["other-device"] = "completed";
            invo.Next = _ => (400, "{\"error_code\":\"SALE_OPEN\",\"message\":\"x\",\"sale\":{\"client_request_id\":\"other-device\",\"item_id\":\"potion\",\"item_quantity\":3,\"unit_price\":\"4.00\"}}");
            yield return Buy(Potion, InvoSaleResult.Checking);
            Assert.AreEqual(12m, last.Pending.TotalPrice);
            Restart();
            yield return Buy(Potion, InvoSaleResult.Sold);
            Assert.AreEqual("other-device", (string)invo.Sent.Last()["client_request_id"]);
            Assert.AreEqual(1, Charges);

            // An answer that cannot be read is no reason to give up, or to sell.
            foreach (string sale in new[] { "", ",\"sale\":null", ",\"sale\":7", ",\"sale\":{\"client_request_id\":\"a\",\"item_id\":\"potion\",\"item_quantity\":1}",
                ",\"sale\":{\"client_request_id\":\"a\",\"item_id\":\"potion\",\"item_quantity\":1,\"unit_price\":\"cheap\"}" })
            {
                invo.Next = _ => (400, "{\"error_code\":\"SALE_OPEN\",\"message\":\"x\"" + sale + "}");
                yield return Buy(Potion, InvoSaleResult.Checking);
            }
        }

        private const string OtherSale = "{\"error_code\":\"SALE_OPEN\",\"message\":\"x\",\"sale\":{\"client_request_id\":\"other-device\",\"item_id\":\"potion\",\"item_quantity\":3,\"unit_price\":\"4.00\"}}";

        [UnityTest]
        public IEnumerator OpenSale_IsTakenOver_AlsoWhenOnlyAsked()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            invo.Next = _ => (502, "{}"); // SALE_OPEN got lost, and the game is started again
            yield return Buy(Potion, InvoSaleResult.Checking);
            Restart();
            invo.Orders["other-device"] = "completed";
            invo.OrderAnswer = (400, OtherSale);
            yield return Check(Potion, InvoSaleResult.Checking);
            Assert.AreEqual("other-device", last.Pending.ClientRequestId);
            Assert.AreEqual("other-device", InvoItemSales.Pending("potion").ClientRequestId);
            Assert.AreEqual(1, invo.Sent.Count, "asking sends no purchase");
            invo.OrderAnswer = null;
            yield return Check(Potion, InvoSaleResult.Sold);
            Assert.AreEqual(1, Charges);
        }

        [UnityTest]
        public IEnumerator AnAnswer_ChangesOnlyTheSaleItIsAbout()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            foreach ((int, string) answer in new[] { (400, OtherSale), (200, "{\"status\":\"success\",\"order_id\":\"ORD_1\"}"), (403, "{\"message\":\"x\"}"), (400, "{\"message\":\"x\"}") })
            {
                using (invo.Hold = new ManualResetEventSlim())
                {
                    int sent = invo.Sent.Count;
                    invo.Next = _ => answer;
                    Task<InvoSaleOutcome> task = InvoItemSales.BuyAsync(Potion);
                    yield return Wait(() => invo.Sent.Count > sent);
                    // Meanwhile the file gets another sale, and another player signs in.
                    string file = SaleFiles.Single();
                    JObject saved = JObject.Parse(File.ReadAllText(file));
                    saved["client_request_id"] = "newer";
                    File.WriteAllText(file, saved.ToString());
                    APIManager.Instance.SetActivePlayer("somebody@example.com", "Player");
                    invo.Hold.Set();
                    yield return Wait(() => task.IsCompleted);
                }
                invo.Hold = null;
                Assert.IsNull(InvoItemSales.Pending("potion"), "nothing for the other player");
                APIManager.Instance.SetActivePlayer(Email, "Player");
                InvoPendingSale kept = InvoItemSales.Pending("potion");
                Assert.AreEqual("newer", kept?.ClientRequestId, answer.ToString());
                Assert.IsTrue(kept.Unsure);
                foreach (string f in SaleFiles) File.Delete(f);
            }
        }

        [UnityTest]
        public IEnumerator BuyWithAnotherSaleOnScreen_SendsNothing()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            invo.Next = _ => (500, "{}");
            yield return Buy(Potion, InvoSaleResult.Checking);
            InvoPendingSale open = last.Pending;
            yield return Run(InvoItemSales.BuyAsync(Potion), InvoSaleResult.Checking); // the screen shows a new sale
            Assert.AreEqual(open.ClientRequestId, last.Pending.ClientRequestId);
            Assert.AreEqual(1, invo.Sent.Count);
        }

        [UnityTest]
        public IEnumerator FileThatCannotBeRead_IsRebuiltFromTheServer()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            invo.ChargeThenLose = true;
            yield return Buy(Potion, InvoSaleResult.Checking);
            string id = last.Pending.ClientRequestId;
            File.WriteAllText(SaleFiles.Single(), "{ half a fi");
            Restart();
            yield return Buy(Potion, InvoSaleResult.NotSaved); // the server does not know the path
            yield return Buy(Potion, InvoSaleResult.NotSaved);
            Assert.AreEqual(1, invo.Sent.Count);

            invo.OpenSales = (200, "{\"sales\":[{\"client_request_id\":\"x\",\"item_id\":\"potion\",\"item_quantity\":1}]}"); // no price
            yield return Buy(Potion, InvoSaleResult.NotSaved);
            Assert.AreEqual(1, invo.Sent.Count);

            invo.OpenSales = (200, "{\"sales\":[{\"client_request_id\":\"" + id + "\",\"item_id\":\"potion\",\"item_quantity\":1,\"unit_price\":\"5.00\"}]}");
            invo.OrderAnswer = (503, "{}");
            yield return Check(Potion, InvoSaleResult.Checking);
            yield return Buy(Potion, InvoSaleResult.Sold);
            Assert.AreEqual(1, Charges);
            Assert.AreEqual(0, SaleFiles.Length);
            yield return Buy(Potion, InvoSaleResult.Sold);
            Assert.AreEqual(2, Charges);
        }

#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
        private static void Mode(string mode) =>
            System.Diagnostics.Process.Start("/bin/chmod", $"{mode} \"{Application.persistentDataPath}\"").WaitForExit();

        [UnityTest]
        public IEnumerator FileThatCannotBeWritten_NothingIsSent()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            Mode("555");
            Task<InvoSaleOutcome> task;
            try
            {
                task = InvoItemSales.BuyAsync(Potion);
                yield return Wait(() => task.IsCompleted);
            }
            finally { Mode("755"); }
            Assert.AreEqual(InvoSaleResult.NotSaved, task.Result.Result);
            Assert.AreEqual(0, invo.Sent.Count);

            // A sale that cannot be saved is not taken over: the old one stays.
            invo.Next = _ => (502, "{}");
            yield return Buy(Potion, InvoSaleResult.Checking);
            string id = last.Pending.ClientRequestId;
            invo.OrderAnswer = (400, OtherSale);
            Mode("555");
            try
            {
                task = InvoItemSales.CheckAsync("potion");
                yield return Wait(() => task.IsCompleted);
            }
            finally { Mode("755"); }
            Assert.AreEqual(InvoSaleResult.NotSaved, task.Result.Result);
            Assert.AreEqual(id, InvoItemSales.Pending("potion").ClientRequestId);
        }
#endif

        [UnityTest]
        public IEnumerator TheFile_HoldsNoEmail_AndAMissingMarkMeansUnsure()
        {
            LogAssert.ignoreFailingMessages = true; // the refusals are logged as errors
            invo.Next = _ => (500, "{}");
            yield return Buy(Potion, InvoSaleResult.Checking);
            string file = SaleFiles.Single(), text = File.ReadAllText(file);
            StringAssert.DoesNotContain("example.com", (Path.GetFileName(file) + text).ToLowerInvariant());

            JObject saved = JObject.Parse(text);
            saved.Remove("unsure");
            File.WriteAllText(file, saved.ToString());
            Assert.IsTrue(InvoItemSales.Pending("potion").Unsure);

            // The same player, written differently.
            APIManager.Instance.SetActivePlayer(" player+test@example.COM", "Player");
            Assert.IsNotNull(InvoItemSales.Pending("potion"));
            APIManager.Instance.SetActivePlayer("somebody@example.com", "Player");
            Assert.IsNull(InvoItemSales.Pending("potion"));
        }
    }
}
