using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace InvoSDK
{
    /// <summary>How a try to buy an item, or a question about an earlier try, ended.</summary>
    public enum InvoSaleResult
    {
        /// <summary>Bought. With a game server, your server hands the item over, once per order.</summary>
        Sold,
        /// <summary>The balance is too low. Nothing was sold.</summary>
        NotEnoughBalance,
        /// <summary>No clear answer yet. Say "We're checking your purchase. You won't be charged twice."
        /// and show <see cref="InvoSaleOutcome.Pending"/>: the next Buy goes on with that sale.</summary>
        Checking,
        /// <summary>An earlier try never went through and cost nothing.</summary>
        NeverSold,
        /// <summary>The sale was refunded, cancelled or failed.</summary>
        Undone,
        /// <summary>Refused for the reason in <see cref="InvoSaleOutcome.Error"/>. Nothing was sold.</summary>
        Refused,
        /// <summary>Nothing was sent, because this device cannot save or read the sale.</summary>
        NotSaved,
        /// <summary>Only from <see cref="InvoItemSales.CheckAsync"/>: there is no open sale.</summary>
        NothingPending
    }

    public sealed class InvoSaleOutcome
    {
        public InvoSaleResult Result { get; internal set; }
        /// <summary>The sale that is still open, or null.</summary>
        public InvoPendingSale Pending { get; internal set; }
        /// <summary>Invo's answer when this very call sold the item. Null otherwise.</summary>
        public PurchaseItemResponse Response { get; internal set; }
        /// <summary>The refusal or failure, if there was one.</summary>
        public InvoApiException Error { get; internal set; }

        internal InvoPendingSale SoldSale;

        /// <summary>
        /// Only after a call with <c>keepUntilSeen</c>: call it when the player closes your "bought" message
        /// with its button. Until then, <see cref="InvoItemSales.CheckAsync"/> says Sold again.
        /// </summary>
        public void Seen()
        {
            if (SoldSale != null) InvoItemSales.Remove(SoldSale);
        }
    }

    /// <summary>
    /// One item sale whose end is not known. Saved in a file before it is sent, so that a lost answer
    /// or a closed game never leads to a second charge. Holds no key, session or plain email.
    /// </summary>
    public sealed class InvoPendingSale
    {
        [JsonProperty("client_request_id")] public string ClientRequestId { get; internal set; }
        [JsonProperty("item_id")] public string ItemId { get; internal set; }
        [JsonProperty("quantity")] public int Quantity { get; internal set; }
        [JsonProperty("unit_price")] public decimal UnitPrice { get; internal set; }
        /// <summary>At least one try ended without a clear answer. True unless the file says otherwise.</summary>
        [JsonProperty("unsure")] public bool Unsure { get; internal set; } = true;

        [JsonProperty("game_id")] internal string GameId;
        [JsonProperty("production")] internal bool Production;
        [JsonProperty("player")] internal string PlayerHash;
        /// <summary>Sold, but the player may not have seen it. No longer an open sale: its ID is never sent again.</summary>
        [JsonProperty("sold")] internal bool Sold;
        [JsonIgnore] internal bool KeepUntilSeen;
        [JsonProperty("last_try")] internal long LastTry; // Unix seconds, for the sandbox without a game server

        [JsonIgnore] public decimal TotalPrice => UnitPrice * Quantity;
        [JsonIgnore] internal string FilePath => InvoItemSales.PathFor(GameId, Production, PlayerHash, ItemId);
    }

    /// <summary>
    /// Buys items with in-game currency and never charges twice for one sale. The rules:
    /// one request ID per sale, saved before it is sent; an open sale goes on with its own ID, quantity
    /// and price; only a known end removes it; nothing is sent unless the player taps Buy.
    /// Call from the main thread. In a WebGL build the browser stores files a moment later, so a tab closed
    /// right after the tap can lose the file; your game server's own record covers that.
    /// </summary>
    public static class InvoItemSales
    {
        private const string OrderNotFound = "Order not found";
        private static readonly TimeSpan NeverSoldAfter = TimeSpan.FromMinutes(15);

        private sealed class NotSavedException : Exception
        {
            public NotSavedException(string message) : base(message) { }
        }

        // Files with a call in flight, and how the sales of this session ended.
        private static readonly HashSet<string> Busy = new HashSet<string>();
        private static readonly Dictionary<string, InvoSaleResult> Ended = new Dictionary<string, InvoSaleResult>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            Busy.Clear();
            Ended.Clear();
        }

        /// <summary>
        /// The active player's open sale of this item, or null. Show ITS quantity and price, not today's.
        /// Also null when the saved file cannot be read; <see cref="CheckAsync"/> sorts that out.
        /// </summary>
        public static InvoPendingSale Pending(string itemId)
        {
            try { return Load(itemId, out _) is { Sold: false } sale ? sale : null; }
            catch (NotSavedException ex) { Debug.LogError($"[InvoSDK] {ex.Message}"); return null; }
        }

        /// <summary>
        /// Asks how an open sale ended. Sells nothing, so call it at the start of the game and when the
        /// item's screen opens. With <paramref name="keepUntilSeen"/>, a Sold is said again at the next check,
        /// also after a restart, until you call <see cref="InvoSaleOutcome.Seen"/>. Without it, you say that
        /// the player sees this answer.
        /// </summary>
        public static Task<InvoSaleOutcome> CheckAsync(string itemId, bool keepUntilSeen = false) => OneAtATime(itemId, async () =>
        {
            InvoPendingSale sale = await FindAsync(itemId);
            if (sale == null) return Done(InvoSaleResult.NothingPending);
            sale.KeepUntilSeen = keepUntilSeen;
            if (!sale.Sold) return await AskAsync(sale, null);
            if (await IsOverAsync(sale)) return End(sale, InvoSaleResult.Undone, null);
            if (!keepUntilSeen) Remove(sale);
            return new InvoSaleOutcome { Result = InvoSaleResult.Sold, SoldSale = sale };
        });

        /// <summary>
        /// Buys an item. Call it only when the player taps Buy. <paramref name="shown"/> is the open sale
        /// whose quantity and price the screen shows, or null when it shows a new sale. If that is no
        /// longer how things stand, nothing is sent, and the outcome says what to show instead.
        /// <paramref name="keepUntilSeen"/>: as in <see cref="CheckAsync"/>. If an earlier sale was sold and not
        /// seen, this says Sold once for that one and sends nothing; the next call buys.
        /// </summary>
        public static Task<InvoSaleOutcome> BuyAsync(InvoSDKItem item, int quantity = 1, InvoPendingSale shown = null,
                                                     bool keepUntilSeen = false)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            return OneAtATime(item.itemId, async () =>
            {
                string player = APIManager.Instance != null ? APIManager.Instance.GetPlayerEmail() : null;
                InvoPendingSale sale = await FindAsync(item.itemId);
                // The tap was the earlier player's. Never buy for the one who signed in while the sale was looked up.
                if (APIManager.Instance != null && !APIManager.Instance.IsActivePlayer(player)) return Done(InvoSaleResult.NothingPending);
                if (sale != null && sale.Sold)
                {
                    Remove(sale); // always, so that nobody is locked out of an item
                    return Done(InvoSaleResult.Sold);
                }
                if (shown != null && sale?.ClientRequestId != shown.ClientRequestId)
                {
                    if (sale != null) return StillOpen(sale, null);
                    return Done(Ended.TryGetValue(shown.ClientRequestId, out var end) ? end : InvoSaleResult.NothingPending);
                }
                if (shown == null && sale != null) return StillOpen(sale, null);

                sale = sale ?? NewSale(item.itemId, quantity, (decimal)item.priceUSD);
                sale.KeepUntilSeen = keepUntilSeen;
                bool wasUnsure = sale.Unsure;
                sale.Unsure = true; // until there is a clear answer
                sale.LastTry = Now();
                Save(sale);
                return await SendAsync(sale, item, wasUnsure);
            });
        }

        private static async Task<InvoSaleOutcome> OneAtATime(string itemId, Func<Task<InvoSaleOutcome>> work)
        {
            string path = NewSale(itemId, 1, 0m).FilePath;
            if (!Busy.Add(path))
                return new InvoSaleOutcome { Result = InvoSaleResult.Checking, Pending = Pending(itemId) };
            try
            {
                return await work();
            }
            catch (NotSavedException ex)
            {
                Debug.LogError($"[InvoSDK] The purchase was not sent. {ex.Message}");
                return new InvoSaleOutcome { Result = InvoSaleResult.NotSaved, Pending = Pending(itemId) };
            }
            finally
            {
                Busy.Remove(path);
            }
        }

        private static async Task<InvoSaleOutcome> SendAsync(InvoPendingSale sale, InvoSDKItem item, bool wasUnsure)
        {
            var api = APIManager.Instance;
            string name = api.GetPlayerName();
            InvoApiException error;
            try
            {
                var response = await api.PurchaseItemAsync(
                    sale.ClientRequestId, api.GetPlayerEmail(), string.IsNullOrWhiteSpace(name) ? "Player" : name,
                    sale.ItemId, item.itemName, sale.Quantity, sale.UnitPrice, sale.TotalPrice,
                    item.category, item.itemDescription);
                if (response == null || !response.IsSuccess || string.IsNullOrEmpty(response.order_id))
                    return StillOpen(sale, null);
                return End(sale, InvoSaleResult.Sold, null, response);
            }
            catch (InvoApiException ex)
            {
                error = ex;
            }

            string code = error.ErrorCode ?? string.Empty;
            JObject body = Read(error.Body);

            if (code == "DUPLICATE_REQUEST" || (error.StatusCode == 409 && code.Length == 0))
            {
                InvoSaleResult? end = EndFor(Text(body?["original_status"]));
                return end.HasValue ? End(sale, end.Value, error) : await AskAsync(sale, error);
            }

            // The game server: this item has another open sale, such as from the player's other device. This
            // one was never sold, also when an earlier try had no answer. So always go on with the other.
            if (code == "SALE_OPEN") return StillOpen(TakeOver(body?["sale"], sale) ?? sale, error);

            // "Not enough balance" has no code, but always this field. Invo looks for the ID before it says
            // so, so nothing was sold by an earlier try either.
            if (error.StatusCode == 400 && body?["required_amount"] != null)
                return End(sale, InvoSaleResult.NotEnoughBalance, error);

            bool neverSent = code == APIManager.GameServerRequiredCode;
            bool clear = neverSent || (error.StatusCode >= 400 && error.StatusCode < 500 && error.StatusCode != 408
                && code != "IDEMPOTENCY_IN_PROGRESS" && body != null);
            if (!clear) return StillOpen(sale, error);
            // A clear no says nothing about an earlier try that had no answer.
            if (wasUnsure) return neverSent ? StillOpen(sale, error) : await AskAsync(sale, error);

            if (error.StatusCode == 401 || error.StatusCode == 403 || error.StatusCode == 429)
            {
                sale.Unsure = false; // not sold, and the same sale can go on later
                Save(sale, sale.ClientRequestId);
                return new InvoSaleOutcome { Result = InvoSaleResult.Refused, Pending = sale, Error = error };
            }
            return End(sale, InvoSaleResult.Refused, error);
        }

        /// <summary>Asks the game server, or in the sandbox without one Invo itself, how the sale ended.</summary>
        private static async Task<InvoSaleOutcome> AskAsync(InvoPendingSale sale, InvoApiException reason)
        {
            var api = APIManager.Instance;
            if (api == null) return StillOpen(sale, reason);
            try
            {
                JObject answer = await api.GetItemOrderAsync(sale.ClientRequestId);
                if (api.HasGameServer)
                {
                    switch (Text(answer?["state"]))
                    {
                        case "sold": return End(sale, InvoSaleResult.Sold, reason);
                        case "over": return End(sale, InvoSaleResult.Undone, reason);
                        case "not_sold": return End(sale, InvoSaleResult.NeverSold, reason);
                    }
                }
                // Invo's own answer, straight or passed on by a game server.
                InvoSaleResult? end = EndFor(Text((answer?["order"] as JObject)?["status"]));
                return end.HasValue ? End(sale, end.Value, reason) : StillOpen(sale, reason);
            }
            catch (InvoApiException ex)
            {
                if (api.HasGameServer && ex.ErrorCode == "SALE_OPEN") // as in SendAsync
                    return StillOpen(TakeOver(Read(ex.Body)?["sale"], sale) ?? sale, ex);
                // With a game server only that server says "never sold": its 404 can also mean that it does
                // not know this path. Straight from the sandbox, Invo's 404 counts 15 minutes after the last try.
                bool never = !api.HasGameServer && ex.StatusCode == 404
                    && Text(Read(ex.Body)?["message"]) == OrderNotFound
                    && Now() - sale.LastTry >= (long)NeverSoldAfter.TotalSeconds;
                return never ? End(sale, InvoSaleResult.NeverSold, reason) : StillOpen(sale, reason ?? ex);
            }
        }

        /// <summary>Was a sold sale refunded or cancelled since? Any other answer, or none, changes nothing.</summary>
        private static async Task<bool> IsOverAsync(InvoPendingSale sale)
        {
            var api = APIManager.Instance;
            if (api == null) return false;
            try
            {
                JObject answer = await api.GetItemOrderAsync(sale.ClientRequestId);
                string state = api.HasGameServer ? Text(answer?["state"]) : null;
                return state == "over"
                    || (state != "sold" && EndFor(Text((answer?["order"] as JObject)?["status"])) == InvoSaleResult.Undone);
            }
            catch (InvoApiException) { return false; }
        }

        private static InvoSaleResult? EndFor(string status)
        {
            switch (status)
            {
                case "completed": return InvoSaleResult.Sold;
                case "refunded": case "cancelled": case "failed": return InvoSaleResult.Undone;
                default: return null;
            }
        }

        private static InvoSaleOutcome Done(InvoSaleResult result) => new InvoSaleOutcome { Result = result };

        private static InvoSaleOutcome StillOpen(InvoPendingSale sale, InvoApiException error)
        {
            Debug.LogWarning($"[InvoSDK] Item sale {sale.ClientRequestId} stays open. {error}"); // no body, no email
            return new InvoSaleOutcome { Result = InvoSaleResult.Checking, Pending = sale, Error = error };
        }

        private static InvoSaleOutcome End(InvoPendingSale sale, InvoSaleResult result, InvoApiException error,
                                           PurchaseItemResponse response = null)
        {
            Ended[sale.ClientRequestId] = result;
            var outcome = new InvoSaleOutcome { Result = result, Response = response, Error = error };
            if (result != InvoSaleResult.Sold || !sale.KeepUntilSeen)
            {
                Remove(sale);
                return outcome;
            }
            // Before anybody is told. If it cannot be saved, the sale stays open, and asking says Sold again.
            outcome.SoldSale = sale;
            sale.Sold = true;
            try { if (SavedId(sale.FilePath) == sale.ClientRequestId) Save(sale, sale.ClientRequestId); }
            catch (NotSavedException ex) { Debug.LogWarning($"[InvoSDK] {ex.Message}"); }
            return outcome;
        }

        /// <summary>Only when the file still has this sale. If it fails, the next tap asks about this sale
        /// again. Nothing is charged twice.</summary>
        internal static void Remove(InvoPendingSale sale)
        {
            try { if (SavedId(sale.FilePath) == sale.ClientRequestId) File.Delete(sale.FilePath); }
            catch (Exception ex) { Debug.LogWarning($"[InvoSDK] {ex.Message}"); }
        }

        // ---- The file ----

        private static async Task<InvoPendingSale> FindAsync(string itemId)
        {
            InvoPendingSale sale = Load(itemId, out bool damaged);
            if (!damaged) return sale;
            InvoPendingSale mine = NewSale(itemId, 1, 0m); // before the wait: the active player may change

            // Unreadable is not the same as "no open sale". The game server has its own record. Without one
            // (sandbox tests only) there is nobody to ask.
            var api = APIManager.Instance;
            if (api != null && api.HasGameServer)
            {
                JArray sales = null;
                try { sales = (await api.GetOpenItemSalesAsync())?["sales"] as JArray; }
                catch (InvoApiException ex) { Debug.LogWarning($"[InvoSDK] {ex}"); }
                if (sales == null)
                    throw new NotSavedException("The saved sale cannot be read, and the game server did not say which sales are open (GET /api/open-sales).");
                foreach (JToken token in sales)
                {
                    if (Text((token as JObject)?["item_id"]) != itemId) continue;
                    sale = TakeOver(token, mine) ?? throw new NotSavedException("The game server's open sale cannot be read.");
                    break;
                }
            }
            try { File.Delete(mine.FilePath + ".damaged"); }
            catch (Exception ex) { throw new NotSavedException(ex.Message); }
            return sale;
        }

        private static InvoPendingSale Load(string itemId, out bool damaged)
        {
            string path = NewSale(itemId, 1, 0m).FilePath;
            try
            {
                if (File.Exists(path))
                {
                    InvoPendingSale sale = null;
                    try { sale = JsonConvert.DeserializeObject<InvoPendingSale>(File.ReadAllText(path)); }
                    catch (Exception) { /* not JSON, or not readable */ }
                    damaged = sale == null || string.IsNullOrEmpty(sale.ClientRequestId) || sale.Quantity < 1 || sale.FilePath != path;
                    if (!damaged) return sale;
                    File.Delete(path + ".damaged");
                    File.Move(path, path + ".damaged");
                }
                damaged = File.Exists(path + ".damaged");
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new NotSavedException($"Cannot read {path}: {ex.Message}");
            }
        }

        /// <summary>The ID in the file, or null.</summary>
        private static string SavedId(string path)
        {
            try { return File.Exists(path) ? Text(Read(File.ReadAllText(path))?["client_request_id"]) : null; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary><paramref name="instead"/>: change the file only if it still has the sale with this ID.</summary>
        private static void Save(InvoPendingSale sale, string instead = null)
        {
            string saved = instead == null ? null : SavedId(sale.FilePath);
            if (saved != null && saved != instead) throw new NotSavedException("Another sale of this item is saved.");
            string path = sale.FilePath, copy = path + ".new", text = JsonConvert.SerializeObject(sale);
            try
            {
                // First a copy, so that a crash never leaves half a file, and a failure leaves the old one.
                File.WriteAllText(copy, text);
                if (File.ReadAllText(copy) != text) throw new IOException("It reads back differently.");
                if (File.Exists(path)) File.Replace(copy, path, null);
                else File.Move(copy, path);
                if (File.ReadAllText(path) != text) throw new IOException("It reads back differently.");
            }
            catch (Exception ex)
            {
                throw new NotSavedException($"Cannot save {path}: {ex.Message}");
            }
        }

        private static InvoPendingSale NewSale(string itemId, int quantity, decimal unitPrice)
        {
            var api = APIManager.Instance;
            return new InvoPendingSale
            {
                ClientRequestId = APIManager.NewClientRequestId(), ItemId = itemId, Quantity = quantity,
                UnitPrice = unitPrice, Unsure = false,
                GameId = api != null ? api.GameId : string.Empty, Production = api != null && api.UseProduction,
                PlayerHash = Hash(((api != null ? api.GetPlayerEmail() : null) ?? string.Empty).Trim().ToLowerInvariant())
            };
        }

        /// <summary>
        /// Saves the game server's sale in place of <paramref name="mine"/>: the same app, player and item, so
        /// the same file. If it cannot be saved, the old one stays. Null when the answer cannot be read.
        /// </summary>
        private static InvoPendingSale TakeOver(JToken token, InvoPendingSale mine)
        {
            string id = Text((token as JObject)?["client_request_id"]);
            if (string.IsNullOrEmpty(id) || Text(token["item_id"]) != mine.ItemId
                || !int.TryParse(token["item_quantity"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int quantity) || quantity < 1
                || !InvoFormat.TryParseAmount(Text(token["unit_price"]), out decimal price)) return null;
            var sale = new InvoPendingSale
            {
                ClientRequestId = id, ItemId = mine.ItemId, Quantity = quantity, UnitPrice = price, Unsure = true,
                GameId = mine.GameId, Production = mine.Production, PlayerHash = mine.PlayerHash, LastTry = mine.LastTry
            };
            Save(sale, mine.ClientRequestId);
            return sale;
        }

        internal static string PathFor(string gameId, bool production, string player, string itemId) =>
            Path.Combine(Application.persistentDataPath, "invo-sale-" + Hash($"{gameId}|{production}|{player}|{itemId}") + ".json");

        private static string Hash(string text)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text)), 0, 16).Replace("-", "").ToLowerInvariant();
        }

        private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        private static string Text(JToken token) =>
            token != null && token.Type == JTokenType.String ? (string)token : null;

        private static JObject Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JObject.Parse(json); }
            catch (JsonException) { return null; }
        }
    }
}
