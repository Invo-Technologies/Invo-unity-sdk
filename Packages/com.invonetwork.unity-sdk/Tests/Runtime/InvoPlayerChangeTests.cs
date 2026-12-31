#if UNITY_EDITOR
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
using InvoSDK.UI.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace InvoSDK.Tests
{
    /// <summary>
    /// Two players share one device: nothing of the first is shown to the second, or done in their name.
    /// Runs in Play Mode against a stand-in for the game server and INVO on this computer.
    /// </summary>
    public class InvoPlayerChangeTests
    {
        private const string Ana = "ana@example.com", Ben = "ben@example.com";
        private const string AnaPhone = "+12025550101", BenPhone = "+12025550102";

        /// <summary>Every request is answered on its own thread, so one answer can wait while others go on.</summary>
        private sealed class StandIn
        {
            public readonly List<string> Asked = new List<string>(); // "path who"
            public readonly Dictionary<string, (int, string)> Say = new Dictionary<string, (int, string)>(); // "path who" -> answer
            private readonly Dictionary<string, ManualResetEventSlim> held = new Dictionary<string, ManualResetEventSlim>();
            private readonly HttpListener listener = new HttpListener();

            public StandIn(int port)
            {
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                _ = Task.Run(Loop);
            }

            public void Stop()
            {
                lock (Asked) foreach (var gate in held.Values) gate.Set();
                listener.Close();
            }

            public void Hold(string what) { lock (Asked) held[what] = new ManualResetEventSlim(); }
            public void Release(string what) { lock (Asked) { held[what].Set(); held.Remove(what); } }
            public int Count(string what) { lock (Asked) return Asked.Count(a => a == what); }

            private void Loop()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext context;
                    try { context = listener.GetContext(); } catch (Exception) { return; }
                    _ = Task.Run(() => Answer(context));
                }
            }

            private void Answer(HttpListenerContext context)
            {
                string path = context.Request.Url.AbsolutePath.Split('/').Last(), text;
                using (var reader = new StreamReader(context.Request.InputStream)) text = reader.ReadToEnd();
                string all = Uri.UnescapeDataString(context.Request.Url.AbsoluteUri) + text + context.Request.Headers["Authorization"];
                string who = all.Contains(Ana) ? "ana" : all.Contains(Ben) ? "ben" : "nobody";
                if (all.Contains("/by-email/")) path = "balance";
                string what = path + " " + who;
                ManualResetEventSlim gate;
                (int status, string text) answer;
                lock (Asked)
                {
                    Asked.Add(what);
                    held.TryGetValue(what, out gate);
                    if (!Say.TryGetValue(what, out answer)) answer = Usual(path, who);
                }
                gate?.Wait(20000);
                try
                {
                    context.Response.StatusCode = answer.status;
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(answer.text);
                    context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    context.Response.Close();
                }
                catch (Exception) { /* the game hung up */ }
            }

            private static (int, string) Usual(string path, string who)
            {
                switch (path)
                {
                    case "balance": return (200, "{\"balances\":[{\"available_balance\":\"" + (who == "ana" ? "900.00" : "5.00") + "\"}]}");
                    case "player-token": return (200, "{\"token\":\"token-" + (who == "ana" ? Ana : Ben) + "\"}");
                    case "pending":
                        return (200, who != "ana" ? "{\"pending\":[]}" : "{\"pending\":[{\"transfer_id\":\"T1\",\"kind\":\"receiving_confirm\",\"flow\":\"send\",\"amount\":\"77.00\",\"currency\":\"Gems\"}]}");
                    case "phone": return (200, "{\"status\":\"updated\",\"identity_rekeyed\":true,\"player_token\":\"token-" + Ana + "\"}");
                    case "available-destinations": return (200, "{\"source_game_id\":\"42\",\"available_games\":[{\"game_id\":\"43\",\"game_name\":\"Other\",\"currency_name\":\"Gold\",\"is_active\":true}]}");
                    case "initiate-send": return (200, "{\"status\":\"success\",\"transaction_id\":\"SEND_1\"}");
                    case "initiate-transfer": return (200, "{\"status\":\"success\",\"transaction_id\":\"MOVE_1\"}");
                    case "open-sales": return (200, "{\"sales\":[]}");
                    case "purchase-item": return (200, "{\"status\":\"success\",\"order_id\":\"ORD_1\",\"new_balance\":\"1.00\"}");
                    default: return (404, "{}");
                }
            }
        }

        private static readonly InvoSDKItem Potion = new InvoSDKItem { itemId = "potion", itemName = "Potion", priceUSD = 5f };

        private StandIn invo;
        private GameObject wallet;
        private readonly List<string> shown = new List<string>();

        private static APIManager Api => APIManager.Instance;
        private static string[] SaleFiles => Directory.GetFiles(Application.persistentDataPath, "invo-sale-*");
        private static FieldInfo Field(Type type, string name) => type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        private void Show(string balance) => shown.Add(balance);

        [UnitySetUp]
        public IEnumerator Before()
        {
#if UNITY_2022_1_OR_NEWER
            UnityEditor.PlayerSettings.insecureHttpOption = UnityEditor.InsecureHttpOption.AlwaysAllowed;
#endif
            foreach (string file in SaleFiles) File.Delete(file);
            // A new one, so that no request of an earlier test is still on its way.
            if (Api != null) UnityEngine.Object.Destroy(Api.gameObject);
            yield return null;
            invo = new StandIn(3988);
            APIManager.ApiBaseForTests = "http://127.0.0.1:3988/api";
            new GameObject("InvoAPI").AddComponent<APIManager>();
            var config = ScriptableObject.CreateInstance<InvoSDKConfig>();
            config.sandboxGameId = "42";
            config.gameServerUrl = "http://127.0.0.1:3988";
            Field(typeof(APIManager), "config").SetValue(Api, config);
            shown.Clear();
            APIManager.BalanceChanged += Show;
        }

        [TearDown]
        public void After()
        {
            APIManager.BalanceChanged -= Show;
            APIManager.ApiBaseForTests = null;
            invo.Stop();
            if (wallet != null) UnityEngine.Object.Destroy(wallet);
            if (Api != null) UnityEngine.Object.Destroy(Api.gameObject);
            foreach (string file in SaleFiles) File.Delete(file);
        }

        private static IEnumerator Wait(Func<bool> done, string what)
        {
            float end = Time.realtimeSinceStartup + 8f;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "took too long: " + what); yield return null; }
        }

        private static IEnumerator Moment() { yield return new WaitForSecondsRealtime(0.5f); }

        private static void SignIn(string email)
        {
            LogAssert.ignoreFailingMessages = true; // refusals are logged as errors
            Api.SetActivePlayer(email, email == Ana ? "Ana" : "Ben", email == Ana ? AnaPhone : BenPhone);
        }

        private IEnumerator NewWallet()
        {
            wallet = UnityEngine.Object.Instantiate(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.invonetwork.unity-sdk/Runtime/Prefabs/InvoSDKWindow.prefab"));
            yield return null; // it opens its first page by itself
        }

        private T Part<T>() where T : Component => wallet.GetComponentInChildren<T>(true);

        /// <summary>Opens the wallet at this part, through all the pages around it.</summary>
        private T Open<T>() where T : Behaviour
        {
            T part = Part<T>();
            wallet.GetComponentInChildren<InvoSDKWindowController>(true).Open(null);
            foreach (InvoSDKWindowManager pages in part.GetComponentsInParent<InvoSDKWindowManager>(true).Reverse())
                pages.ShowPanel(pages.panels.First(p => part.transform.IsChildOf(p.panel.transform)).panelId);
            Assert.IsTrue(part.isActiveAndEnabled, typeof(T).Name + " is open");
            return part;
        }

        /// <summary>Everything a player could read in this part, also in pages that are closed right now.</summary>
        private static string TextOf(Component part) =>
            string.Join("\n", part.GetComponentsInChildren<TMP_Text>(true).Select(t => t.text));

        // ---- The balance ----

        [UnityTest]
        public IEnumerator Balance_OnItsWayForTheEarlierPlayer_IsNotShownToTheNext()
        {
            invo.Hold("balance ana");
            SignIn(Ana);
            yield return Wait(() => invo.Count("balance ana") > 0, "the question about Ana");
            SignIn(Ben);
            shown.Clear();
            invo.Release("balance ana");
            yield return Wait(() => shown.Contains("5.00"), "Ben's balance, without waiting for the next round");
            CollectionAssert.DoesNotContain(shown, "900.00");
            Assert.AreEqual("5.00", Api.LastBalance);
        }

        [UnityTest]
        public IEnumerator Balance_OfTheEarlierPlayer_IsGoneAtOnce()
        {
            SignIn(Ana);
            yield return Wait(() => Api.LastBalance == "900.00", "Ana's balance");
            invo.Hold("balance ben");
            SignIn(Ben);
            Assert.AreEqual("-", Api.LastBalance);
            Assert.AreEqual("-", shown.Last());
            invo.Release("balance ben");
            yield return Wait(() => Api.LastBalance == "5.00", "Ben's balance");
        }

        [UnityTest]
        public IEnumerator Balance_FailureOfTheEarlierPlayer_DoesNotSlowTheNextDown()
        {
            invo.Say["balance ana"] = (429, "{\"retry_after\":60}");
            invo.Hold("balance ana");
            SignIn(Ana);
            yield return Wait(() => invo.Count("balance ana") > 0, "the question about Ana");
            SignIn(Ben);
            invo.Release("balance ana");
            yield return Wait(() => Api.LastBalance == "5.00", "Ben's balance");
        }

        [UnityTest]
        public IEnumerator Balance_AfterSigningOut_StaysUnknown()
        {
            invo.Hold("balance ana");
            SignIn(Ana);
            yield return Wait(() => invo.Count("balance ana") > 0, "the question about Ana");
            Api.SetActivePlayer(null, null);
            invo.Release("balance ana");
            yield return Moment();
            Assert.AreEqual("-", Api.LastBalance);
        }

        // ---- Phone, token, pending list ----

        [UnityTest]
        public IEnumerator PhoneChange_OfTheEarlierPlayer_DoesNotChangeTheNext()
        {
            SignIn(Ana);
            invo.Hold("phone ana");
            Task change = Api.ChangePlayerPhoneAsync("+12025550199");
            yield return Wait(() => invo.Count("phone ana") > 0, "the change");
            SignIn(Ben);
            invo.Release("phone ana");
            yield return Wait(() => change.IsCompleted, "the answer");
            Assert.AreEqual(BenPhone, Api.GetPlayerPhone());
            Task<string> token = Api.GetPlayerTokenAsync();
            yield return Wait(() => token.IsCompleted, "Ben's token");
            Assert.AreEqual("token-" + Ben, token.Result);
        }

        [UnityTest]
        public IEnumerator PendingList_OfTheEarlierPlayer_IsNotAnsweredToTheNext()
        {
            SignIn(Ana);
            invo.Hold("pending ana");
            Task<PendingActionsResponse> list = Api.GetPendingActionsAsync();
            yield return Wait(() => invo.Count("pending ana") > 0, "the question");
            SignIn(Ben);
            invo.Release("pending ana");
            yield return Wait(() => list.IsCompleted, "the answer");
            Assert.AreEqual("SDK_PLAYER_CHANGED", (list.Exception?.InnerException as InvoApiException)?.ErrorCode);
        }

        [UnityTest]
        public IEnumerator RefusedToken_NothingIsRepeatedForTheNextPlayer()
        {
            SignIn(Ana);
            invo.Say["approve ana"] = (401, "{\"code\":\"SDK_TOKEN_EXPIRED\"}");
            invo.Hold("approve ana");
            Task settle = Api.SettleDeviceApprovalAsync("T1", InvoApprovalFlow.Send, "device");
            yield return Wait(() => invo.Count("approve ana") > 0, "Ana's approval");
            SignIn(Ben);
            invo.Release("approve ana");
            yield return Wait(() => settle.IsCompleted, "the answer");
            Assert.AreEqual(0, invo.Count("approve ben"));
            Assert.AreEqual("SDK_PLAYER_CHANGED", (settle.Exception?.InnerException as InvoApiException)?.ErrorCode);
        }

        // ---- Items ----

        [UnityTest]
        public IEnumerator Buy_WhileTheSavedSalesAreRead_IsNotSentForTheNextPlayer()
        {
            SignIn(Ana);
            // A saved sale that can't be read: the game server is asked first.
            string file = (string)typeof(InvoItemSales).GetMethod("PathFor", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[]
            {
                Api.GameId, Api.UseProduction,
                typeof(InvoItemSales).GetMethod("Hash", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { Ana }), "potion"
            });
            File.WriteAllText(file, "not JSON");
            invo.Hold("open-sales nobody");
            Task<InvoSaleOutcome> buy = InvoItemSales.BuyAsync(Potion);
            yield return Wait(() => invo.Count("open-sales nobody") > 0, "the question");
            SignIn(Ben);
            invo.Release("open-sales nobody");
            yield return Wait(() => buy.IsCompleted, "the answer");
            Assert.AreEqual(0, invo.Count("purchase-item ben") + invo.Count("purchase-item ana"));
            Assert.AreEqual(InvoSaleResult.NothingPending, buy.Result.Result);
        }

        [UnityTest]
        public IEnumerator ConfirmPanel_OpenedByTheEarlierPlayer_IsNotOneTapFromBuyingForTheNext()
        {
            SignIn(Ana);
            yield return NewWallet();
            var items = Open<ItemPurchasePanel>();
            typeof(ItemPurchasePanel).GetMethod("OnPurchaseClicked", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(items, new object[] { Potion });
            var panel = Part<ItemPurchaseConfirmPanel>();
            var buy = (Button)Field(typeof(ItemPurchaseConfirmPanel), "confirmButton").GetValue(panel);
            yield return Wait(() => buy.interactable, "the button");
            SignIn(Ben);
            buy.onClick.Invoke();
            yield return Moment();
            Assert.AreEqual(0, invo.Count("purchase-item ben") + invo.Count("purchase-item ana"));
            Assert.IsFalse(panel.gameObject.activeSelf);
        }

        [UnityTest]
        public IEnumerator ConfirmPanel_TheAnswerOfTheEarlierPlayer_IsKeptForThem()
        {
            SignIn(Ana);
            yield return NewWallet();
            var items = Open<ItemPurchasePanel>();
            var tap = typeof(ItemPurchasePanel).GetMethod("OnPurchaseClicked", BindingFlags.NonPublic | BindingFlags.Instance);
            tap.Invoke(items, new object[] { Potion });
            var panel = Part<ItemPurchaseConfirmPanel>();
            var buy = (Button)Field(typeof(ItemPurchaseConfirmPanel), "confirmButton").GetValue(panel);
            yield return Wait(() => buy.interactable, "the button");
            invo.Hold("purchase-item ana");
            buy.onClick.Invoke();
            yield return Wait(() => invo.Count("purchase-item ana") > 0, "the purchase");
            SignIn(Ben);
            invo.Release("purchase-item ana");
            yield return Moment();
            Assert.IsFalse(panel.gameObject.activeSelf);
            tap.Invoke(items, new object[] { Potion });
            yield return Wait(() => buy.interactable, "Ben's button");
            StringAssert.DoesNotContain("Complete", TextOf(panel));
            SignIn(Ana);
            tap.Invoke(items, new object[] { Potion });
            yield return Wait(() => TextOf(panel).Contains("Purchase Complete"), "Ana's news");
        }

        // ---- The other pages ----

        [UnityTest]
        public IEnumerator CollectPanel_ForgetsTheEarlierPlayer()
        {
            SignIn(Ana);
            yield return NewWallet();
            var panel = Open<InvoCollectPanel>();
            yield return Wait(() => TextOf(panel).Contains("77.00"), "Ana's list");
            invo.Hold("pending ben");
            SignIn(Ben);
            yield return null;
            StringAssert.DoesNotContain("77.00", TextOf(panel));
            invo.Release("pending ben");
            yield return Wait(() => invo.Count("pending ben") > 0, "Ben's list, at once");
        }

        [UnityTest]
        public IEnumerator PhonePanel_ForgetsTheEarlierPlayersRequest()
        {
            SignIn(Ana);
            yield return NewWallet();
            var panel = Open<InvoPhoneSettingsPanel>();
            invo.Say["phone ana"] = (409, "{\"code\":\"PHONE_CHANGE_REQUIRES_VERIFICATION\"}");
            invo.Say["change-requests ana"] = (200, "{\"change_request_id\":\"PC1\",\"status\":\"pending\"}");
            invo.Say["PC1 nobody"] = (200, "{\"change_request_id\":\"PC1\",\"status\":\"confirmed\"}");
            panel.pollSeconds = 1f;
            panel.newPhoneInput.text = "+12025550199";
            panel.updateButton.onClick.Invoke();
            yield return Wait(() => panel.pendingSection.activeSelf, "the request");
            SignIn(Ben);
            Assert.IsFalse(panel.pendingSection.activeSelf);
            StringAssert.DoesNotContain("0199", TextOf(panel));
            yield return new WaitForSecondsRealtime(2f);
            Assert.AreEqual(BenPhone, Api.GetPlayerPhone());
        }

        private static readonly string[] When = { "typed", "started", "on its way" };

        [UnityTest]
        public IEnumerator SendPanel_ForgetsTheEarlierPlayersSend([ValueSource(nameof(When))] string when) =>
            Moves<SenderCurrencyPanel>(when, "initiate-send", p => p.receiverPhoneInput, p => p.amountInput, p => p.nextButtonStep1, p => p.confirmButtonStep2, "currentTransactionId", "currentClientRequestId");

        [UnityTest]
        public IEnumerator TransferPanel_ForgetsTheEarlierPlayersTransfer([ValueSource(nameof(When))] string when) =>
            Moves<TransferCurrencyPanel>(when, "initiate-transfer", p => p.receiverPhoneInput, p => p.amountInputField, p => p.step1NextButton, p => p.step2NextButton, "_transactionId", "_clientRequestId");

        private IEnumerator Moves<T>(string when, string path, Func<T, TMP_InputField> phone, Func<T, TMP_InputField> amount,
                                     Func<T, Button> next, Func<T, Button> confirm, string transaction, string request) where T : Behaviour
        {
            SignIn(Ana);
            yield return NewWallet();
            T panel = Open<T>();
            yield return Wait(() => invo.Count("available-destinations nobody") > 0, "the games");
            yield return Moment();
            if (phone(panel) != null) phone(panel).text = "+12025550155";
            amount(panel).text = "33";
            if (when != "typed")
            {
                next(panel).onClick.Invoke();
                if (when == "on its way") invo.Hold(path + " ana");
                confirm(panel).onClick.Invoke();
                yield return Wait(() => invo.Count(path + " ana") > 0, "it is sent");
                if (when == "started") yield return Wait(() => Field(typeof(T), transaction).GetValue(panel) != null, "it is known");
            }
            SignIn(Ben);
            if (when == "on its way") invo.Release(path + " ana");
            yield return Moment();
            Assert.IsNull(Field(typeof(T), transaction).GetValue(panel));
            Assert.IsNull(Field(typeof(T), request).GetValue(panel));
            Assert.AreEqual(string.Empty, amount(panel).text);
            StringAssert.DoesNotContain("0155", TextOf(panel));
            Assert.AreEqual(0, invo.Count("begin ben"));
        }
    }
}
#endif
