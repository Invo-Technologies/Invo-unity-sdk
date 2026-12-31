using System;
using System.Collections;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace InvoSDK.UI
{
    /// <summary>
    /// Confirmation step for an in-game-currency item purchase.
    ///
    /// The panel instance is reused for every purchase in a session, so every field that
    /// <see cref="ConfirmPurchase"/> mutates has to be reset in <see cref="Setup"/> — the button
    /// used to stay dead after the first successful purchase because only the error paths
    /// restored it.
    /// </summary>
    public class ItemPurchaseConfirmPanel : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] private Image itemImage;
        [SerializeField] private TMP_Text itemNameText;
        [SerializeField] private TMP_Text itemRarityText;
        [SerializeField] private TMP_Text itemDescriptionText;

        [Header("Details Section")]
        [SerializeField] private TMP_Text priceText;
        [SerializeField] private TMP_Text playerNameText;
        [SerializeField] private TMP_Text gameNameText;
        [Tooltip("Optional. Updated straight from the purchase response so the player does not " +
                 "have to wait for the next balance poll.")]
        [SerializeField] private TMP_Text balanceText;

        [Header("Action Buttons")]
        [SerializeField] private Button cancelButton;
        [SerializeField] private Button confirmButton;
        [SerializeField] private TMP_Text confirmButtonText;

        [Header("Warnings / Notes")]
        [SerializeField] private TMP_Text warningText;
        [SerializeField] private TMP_Text infoText;

        // TODO: no quantity control exists in this layout. The API accepts 1..1000 and requires
        // total_price == unit_price * quantity, so the invariant is computed explicitly below;
        // wire a stepper to this value when the layout gains one.
        private const int PurchaseQuantity = 1;

        private const string DefaultConfirmLabel = "Purchase";
        private const int FallbackCooldownSeconds = 30;
        private const int MaxCooldownSeconds = 600;

        private InvoSDKItem currentItem;

        // The open sale the panel shows, or null for a new one. InvoItemSales keeps it on disk: closing
        // this panel or the game used to drop the request ID, and the next tap could charge again.
        private InvoPendingSale shownSale;

        // Grows with every Setup. An answer for an earlier Setup must not change what is shown now.
        private int visit;

        // "Purchase Complete" stays until the player presses Done, and only Done counts as seen. However else the
        // panel or the wallet goes away, the next Setup says it again: the player would buy once more.
        private const string DoneLabel = "Done";
        private string cancelLabel; // the Cancel button's own text
        private bool cancelHidden;

        /// <summary>False when the panel shows something else by now, or is gone.</summary>
        private bool StillShows(int atVisit) => this != null && atVisit == visit;

        private const string CheckingMessage = "We're checking your purchase. You won't be charged twice.";

        private bool isPurchasing;
        private bool isComplete;
        private Coroutine cooldownRoutine;

        private void Awake() => APIManager.ActivePlayerChanged += OnPlayerChanged;
        private void OnDestroy() => APIManager.ActivePlayerChanged -= OnPlayerChanged;

        /// <summary>The panel was opened by the earlier player: the next one must open the item themselves, so
        /// that one tap never buys. A purchase on its way goes on, and its buyer sees it at the next opening.</summary>
        private void OnPlayerChanged()
        {
            ResetPurchaseState();
            currentItem = null;
            ClosePanel();
        }

        /// <summary>
        /// Initialize confirm panel with item data. Also resets all transient purchase state.
        /// </summary>
        public void Setup(InvoSDKItem item)
        {
            currentItem = item;
            if (item == null)
            {
                Debug.LogError("[InvoSDK] ItemPurchaseConfirmPanel.Setup called with a null item.");
                return;
            }

            ResetPurchaseState();

            var api = APIManager.Instance;

            // --- Top Section ---
            SetText(itemNameText, item.itemName);
            // ToUpperInvariant, not ToUpper: the Turkish 'i' would otherwise change the word, and
            // a blank rarity used to throw a NullReferenceException here.
            SetText(itemRarityText, string.IsNullOrWhiteSpace(item.rarity)
                ? string.Empty
                : item.rarity.ToUpperInvariant());
            SetText(itemDescriptionText, item.itemDescription);

            // --- Details Section ---
            SetText(playerNameText, ResolvePlayerName(api));
            SetText(gameNameText, api != null ? api.GetGameName() : string.Empty);
            SetText(balanceText, string.Empty);

            // --- Image ---
            if (item.itemSprite != null)
            {
                if (itemImage != null) itemImage.sprite = item.itemSprite;
            }
            else if (itemImage != null)
            {
                _ = InvoImageLoader.LoadIntoAsync(item.imageUrl, itemImage);
            }

            // --- Info & Warning ---
            // ShowWarning, not SetText: a previous run may have hidden the label.
            ShowWarning("This action cannot be undone.");
            ShowSale(InvoItemSales.Pending(item.itemId));

            // --- Button Events ---
            if (cancelButton != null)
            {
                cancelButton.onClick.RemoveAllListeners();
                cancelButton.onClick.AddListener(ClosePanel);
            }

            if (confirmButton != null)
            {
                confirmButton.onClick.RemoveAllListeners();
                confirmButton.onClick.AddListener(() => _ = ConfirmPurchase());
            }

            _ = CheckEarlierSale();
        }

        /// <summary>
        /// Shows an open sale with ITS quantity and price, because that is what the button goes on with,
        /// or a new sale at today's price.
        /// </summary>
        private void ShowSale(InvoPendingSale sale)
        {
            shownSale = sale;
            // InvoSDKItem.priceUSD is a float and the name is misleading: item purchases settle in
            // GAME CURRENCY, not USD. Label it with the game currency so the player is not told "USD"
            // for something charged in Gems.
            int quantity = sale?.Quantity ?? PurchaseQuantity;
            decimal total = sale?.TotalPrice ?? (decimal)currentItem.priceUSD * PurchaseQuantity;
            string currency = APIManager.Instance != null ? APIManager.Instance.GetGameCurrency() : string.Empty;
            SetText(priceText, FormatCurrency(total, currency) + (quantity == 1 ? string.Empty : $" for {quantity}"));
            SetText(infoText, string.IsNullOrEmpty(currency)
                ? "This item will be purchased using your in-game balance."
                : $"This item will be purchased using your {currency} balance.");
            if (sale != null && sale.Unsure) ShowWarning(CheckingMessage);
        }

        /// <summary>Asks how an open sale of this item ended. Never sends a purchase.</summary>
        private async Task CheckEarlierSale()
        {
            if (APIManager.Instance == null) return;
            int mine = visit;
            isPurchasing = true;
            if (confirmButton != null) confirmButton.interactable = false;

            InvoSaleOutcome outcome = null;
            try { outcome = await InvoItemSales.CheckAsync(currentItem.itemId, keepUntilSeen: true); }
            catch (Exception ex) { Debug.LogError($"[InvoSDK] Earlier purchase not checked: {ex.Message}"); }
            if (!StillShows(mine)) return;

            isPurchasing = false;
            if (outcome != null && outcome.Result == InvoSaleResult.Sold)
            {
                // The player may be about to tap for exactly this purchase, so the button stays off: that
                // tap would be a second charge. Opening the item again starts a new purchase.
                ShowComplete("Your earlier purchase went through. To buy another one, open this item again.", outcome);
                RefreshBalanceFromServer();
                return;
            }
            if (confirmButton != null) confirmButton.interactable = true;
            if (outcome == null || outcome.Result == InvoSaleResult.NothingPending) return;
            ShowSale(outcome.Pending);
            switch (outcome.Result)
            {
                case InvoSaleResult.NeverSold:
                case InvoSaleResult.Undone:
                    ShowWarning(DescribeEnd(outcome.Result));
                    RefreshBalanceFromServer();
                    break;
                case InvoSaleResult.NotSaved:
                    ShowWarning(DescribeEnd(outcome.Result));
                    break;
            }
        }

        private void ResetPurchaseState()
        {
            StopCooldown();
            isPurchasing = false;
            isComplete = false;
            shownSale = null;
            visit++;
            TMP_Text cancelText = CancelText();
            if (cancelText != null) cancelText.text = cancelLabel ?? (cancelLabel = cancelText.text);
            if (cancelHidden) cancelButton.gameObject.SetActive(true);
            cancelHidden = false;

            // Restored here, not only in the error paths: the panel is reused, and the success
            // path leaving the button disabled made the second purchase of a session impossible.
            if (confirmButton != null) confirmButton.interactable = true;
            SetText(confirmButtonText, DefaultConfirmLabel);
        }

        private void OnDisable()
        {
            StopCooldown();
            isPurchasing = false;
        }

        /// <summary>
        /// Confirms purchase and triggers backend call.
        /// </summary>
        private async Task ConfirmPurchase()
        {
            if (isPurchasing || isComplete) return;

            if (currentItem == null)
            {
                ShowWarning("Nothing selected to purchase.");
                return;
            }

            var api = APIManager.Instance;
            if (api == null)
            {
                ShowWarning("The store is not ready yet. Try again in a moment.");
                Debug.LogError("[InvoSDK] APIManager.Instance is null — add the APIManager prefab to the scene.");
                return;
            }

            int mine = visit;
            isPurchasing = true;
            if (confirmButton != null) confirmButton.interactable = false;
            SetText(confirmButtonText, "Processing...");
            ShowWarning(string.Empty);

            InvoSaleOutcome outcome = null;
            try
            {
                outcome = await InvoItemSales.BuyAsync(currentItem, PurchaseQuantity, shownSale, keepUntilSeen: true);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[InvoSDK] Purchase exception: {ex.Message}");
            }
            if (!StillShows(mine)) return;
            isPurchasing = false;

            // An unexpected failure: the sale is saved, so the next tap goes on with it.
            ShowOutcome(outcome ?? new InvoSaleOutcome
            {
                Result = InvoSaleResult.Checking,
                Pending = InvoItemSales.Pending(currentItem.itemId)
            });
        }

        /// <summary>Sold: nothing more can be bought here until the next <see cref="Setup"/>.</summary>
        private void ShowComplete(string message, InvoSaleOutcome sold)
        {
            isComplete = true;
            SetText(confirmButtonText, "Purchase Complete");
            if (confirmButton != null) confirmButton.interactable = false;
            ShowWarning(message);

            // Cancel becomes Done, not Buy: a quick second tap on Buy must not count as seen.
            Button done = cancelButton;
            TMP_Text doneText = CancelText();
            if (doneText == null) // a layout of your own, without a Cancel button that has a text
            {
                cancelHidden = cancelButton != null && cancelButton.gameObject.activeSelf;
                if (cancelHidden) cancelButton.gameObject.SetActive(false);
                done = confirmButton;
                doneText = confirmButtonText;
                ShowWarning(string.IsNullOrEmpty(message) ? "Purchase Complete" : message);
            }
            SetText(doneText, DoneLabel);
            if (done == null) return;
            done.interactable = true;
            done.onClick.RemoveAllListeners();
            done.onClick.AddListener(() =>
            {
                sold.Seen();
                ClosePanel();
            });
        }

        private TMP_Text CancelText() =>
            cancelButton != null ? cancelButton.GetComponentInChildren<TMP_Text>(true) : null;

        private void ShowOutcome(InvoSaleOutcome outcome)
        {
            if (outcome.Result == InvoSaleResult.Sold)
            {
                Debug.Log($"[InvoSDK] Purchased: {currentItem.itemName}");
                ShowComplete(outcome.Response != null ? string.Empty : "This purchase already went through.", outcome);
                if (outcome.Response != null) ApplyNewBalance(outcome.Response);
                else RefreshBalanceFromServer();
                return;
            }

            ShowSale(outcome.Pending);
            SetText(confirmButtonText, outcome.Pending != null ? "Try Again" : DefaultConfirmLabel);
            if (confirmButton != null) confirmButton.interactable = true;

            InvoApiException error = outcome.Error;
            if (outcome.Result == InvoSaleResult.Checking)
                ShowWarning(CheckingMessage);
            else if (outcome.Result == InvoSaleResult.Refused)
            {
                Debug.LogError($"[InvoSDK] Purchase failed. {error}");
                ShowWarning(DescribeError(error));
            }
            else
            {
                ShowWarning(DescribeEnd(outcome.Result));
                RefreshBalanceFromServer();
            }

            if (error != null && error.IsRateLimited)
            {
                // The anti-abuse lockouts (insufficient balance, rapid same-item, per-player spam, invalid
                // item, malformed request) all land here. Re-enabling the button lets the player hammer it
                // and extend their own cooldown, so hold it for retry_after.
                int seconds = Mathf.Clamp(error.RetryAfterSeconds ?? FallbackCooldownSeconds, 1, MaxCooldownSeconds);
                Debug.LogWarning($"[InvoSDK] Purchase throttled for {seconds}s. {error}");
                if (outcome.Result == InvoSaleResult.Refused)
                    ShowWarning("Too many attempts. Please wait before trying again.");
                StartCooldown(seconds);
            }
        }

        private static string DescribeEnd(InvoSaleResult result)
        {
            switch (result)
            {
                case InvoSaleResult.NotEnoughBalance: return "You do not have enough balance for this item.";
                case InvoSaleResult.NeverSold: return "Your earlier purchase did not go through. You were not charged.";
                case InvoSaleResult.Undone: return "Your earlier purchase was cancelled or refunded.";
                case InvoSaleResult.NotSaved: return "This device could not save the purchase, so it was not sent.";
                default: return string.Empty;
            }
        }

        private static string DescribeError(InvoApiException ex)
        {
            if (ex.StatusCode == 401 || ex.StatusCode == 403)
                return "This game is not authorised to complete the purchase.";
            switch (ex.ErrorCode)
            {
                case "SDK_GAME_SERVER_REQUIRED": return "The store is not set up yet.";
                case "PRICE_CHANGED": return "The price has changed. Open the shop again.";
                case "ALREADY_OWNED": return "You already have this item.";
                case "PHONE_SHARE_APPROVAL_REQUIRED": return "Your phone number is used by another account. Approve sharing it first.";
            }
            // Never render ex.Body: it is the raw response and may contain PII.
            return "That purchase could not be completed.";
        }

        private void StartCooldown(int seconds)
        {
            StopCooldown();
            if (confirmButton != null) confirmButton.interactable = false;

            if (!isActiveAndEnabled)
            {
                SetText(confirmButtonText, DefaultConfirmLabel);
                return;
            }

            cooldownRoutine = StartCoroutine(CooldownRoutine(seconds));
        }

        private void StopCooldown()
        {
            if (cooldownRoutine != null)
            {
                StopCoroutine(cooldownRoutine);
                cooldownRoutine = null;
            }
        }

        private IEnumerator CooldownRoutine(int seconds)
        {
            int remaining = seconds;
            while (remaining > 0)
            {
                SetText(confirmButtonText, $"Try again in {remaining}s");
                yield return new WaitForSecondsRealtime(1f);
                remaining--;
            }

            cooldownRoutine = null;
            SetText(confirmButtonText, DefaultConfirmLabel);
            if (!isComplete && confirmButton != null)
                confirmButton.interactable = true;
        }

        /// <summary>
        /// new_balance is the canonical top-level field of the write-response contract;
        /// balance_info.new_balance is the legacy nested copy and is only a fallback.
        /// </summary>
        private void ApplyNewBalance(PurchaseItemResponse response)
        {
            if (response == null) return;

            // Interpolated rather than cast so this keeps compiling whether the model declares
            // new_balance as a string or a decimal.
            string newBalance = $"{response.new_balance}";
            if (string.IsNullOrWhiteSpace(newBalance) && response.balance_info != null)
                newBalance = response.balance_info.new_balance;

            if (!string.IsNullOrWhiteSpace(newBalance))
            {
                string currency = $"{response.currency_name}";
                if (string.IsNullOrWhiteSpace(currency) && response.purchase_details != null)
                    currency = response.purchase_details.currency_name;
                if (string.IsNullOrWhiteSpace(currency) && APIManager.Instance != null)
                    currency = APIManager.Instance.GetGameCurrency();

                SetText(balanceText, string.IsNullOrWhiteSpace(currency)
                    ? newBalance
                    : $"{newBalance} {currency}");
            }

            RefreshBalanceFromServer();
        }

        /// <summary>Kicks the shared balance label immediately instead of waiting out the poll interval.</summary>
        private void RefreshBalanceFromServer()
        {
            if (APIManager.Instance != null)
                APIManager.Instance.StartBalancePolling();
        }

        private static string ResolvePlayerName(APIManager api)
        {
            // The name, never the email: every receipt and every purchase record used to read
            // "Test Player", and this label used to render the player's email address.
            string name = api != null ? api.GetPlayerName() : null;
            return string.IsNullOrWhiteSpace(name) ? "Player" : name;
        }

        /// <summary>Display-only formatting. Wire values always go through InvoFormat.Amount.</summary>
        private static string FormatCurrency(decimal amount, string currency) =>
            string.IsNullOrEmpty(currency) ? $"{amount:0.##}" : $"{amount:0.##} {currency}";

        private void ShowWarning(string message)
        {
            if (warningText == null) return;
            warningText.text = message;
            warningText.gameObject.SetActive(!string.IsNullOrEmpty(message));
        }

        private static void SetText(TMP_Text label, string value)
        {
            if (label != null)
                label.text = value ?? string.Empty;
        }

        private void ClosePanel()
        {
            gameObject.SetActive(false);
        }
    }
}
