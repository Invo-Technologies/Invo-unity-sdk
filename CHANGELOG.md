# Changelog

All notable changes to the InvoSDK Unity plugin are documented here.

Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/);
this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [3.1.3] - 2026-12-31

**Update if more than one player can sign in on one device.** Until now, some things of the first player could reach
the next one after `SetActivePlayer`. Nothing was renamed or removed.

### Fixed

- **The balance of the earlier player is no longer shown to the next.** When a balance request was on its way during
  `SetActivePlayer`, its answer was raised through `BalanceChanged` as the new player's, and the new player's own
  balance was only read at the next round. Now that answer is dropped, the new player's balance is read at once, and
  `LastBalance` is "-" until it is known.
- **One tap can't buy in a panel that somebody else opened.** The confirm panel of the Items page stayed open for the
  next player, whose single tap then bought. It now closes. A purchase on its way goes on, and its buyer sees the
  result at the next opening.
- **`InvoItemSales.BuyAsync` never buys for another player than the one who tapped**, also when a damaged file makes it
  ask the game server first. It then sends nothing and says `NothingPending`.
- **A phone change of the earlier player no longer changes the next player's phone number and player token** in the
  SDK. The phone page also forgets an unconfirmed change.
- **A call that INVO refused for its player token is not repeated for the next player.** It fails with
  `SDK_PLAYER_CHANGED`, the code that a change of player already had.
- **`GetPendingActionsAsync` does not answer the next player with the earlier player's list**, but fails with
  `SDK_PLAYER_CHANGED`. The Collect page empties at once.
- **Send and Transfer start again for the next player**: the phone number, the amount and a transaction that waits for
  approval are gone. A running phone approval ends, and nothing is sent.
- The top-up page never opens a checkout that the earlier player asked for.

### Added

- `APIManager.ActivePlayerChanged`. Use it in your own screens: take away everything about the earlier player, also a
  first tap when your shop asks for two.

---

## [3.1.2] — 2026-12-30

**Update if you use the Items page or the README's purchase example.** In 3.1.1 both can charge a player twice, or
show a purchase that did not happen.

Also editor and error-message improvements for the new key prefixes, and the Asset Store layout.

### Fixed

- **Closing the Items page or the game no longer forgets an unfinished purchase.** When the answer to a purchase was
  lost, the confirm panel dropped the request ID on the next opening, and the next tap could charge again. The sale is
  now saved in a file before it is sent, and goes on with its own ID, quantity and price until its end is known.
  When it turns out to be sold, the button stays off until the item is opened again.
- **"Purchase Complete" stays until the player presses Done.** It closed by itself after about a second. If the
  player closed the wallet, changed the page or left the game before seeing it, the next opening of the item says it
  first, before the item can be bought again.
- **An unfinished or refused purchase is no longer shown as "Purchase Complete".** The panel read every 409 as bought,
  also `IDEMPOTENCY_IN_PROGRESS`, where the first try can still fail. Now only `DUPLICATE_REQUEST` with
  `original_status` `completed` counts.
- **"Not enough balance" is shown again.** INVO marks it with the field `required_amount`, not with an error code.
- The docs said that a network error means the request never reached the server. It can also mean that only the answer
  was lost. The SDK itself has never sent a purchase again by itself, and a test now checks that: only a tap does.
- The README's purchase example kept its request ID in memory only, shared it between items, and gave the item on
  every 409.

### Added

- `InvoItemSales` (`BuyAsync`, `CheckAsync`, `Pending`) for your own shop screens. The Items page uses it. With
  `keepUntilSeen: true`, a sale is reported as sold until you call `InvoSaleOutcome.Seen()`.
- With a game server, answer two more paths: `GET /api/item-purchases/order-details` and `GET /api/open-sales`. See
  "Purchase with in-game currency" in the README. An older server keeps working, but a purchase that never reached
  INVO then stays open until the player taps Buy again, and an item whose saved file is damaged cannot be bought on
  that device.
- **A clear message for a key sent to the wrong environment.** When the API answers 401
  `KEY_FOR_OTHER_ENVIRONMENT`, `InvoApiException.Message` now says to check Sandbox/Production in
  Tools > Invo SDK > Settings, and the new `InvoApiException.IsKeyForOtherEnvironment` is true. The
  Settings window's **Test** button shows the same message.
- **Live keys are flagged in sandbox slots.** A key starting with `ivsdk_live_` shows **Live key**
  and a warning that production keys belong on your game server only.
- **Asset Store layout.** `Tools/AssetStore/stage.py` lays the SDK out as plain assets under
  `Assets/InvoSDK` (no `package.json`, the demo in `Demo/`, no tests), which is the format the Asset
  Store accepts. The git URL install is unchanged. The Asset Store copy is under the Asset Store
  EULA, has no license file of its own and lists the third-party components (Inter font, QR
  encoder) in `Third-Party Notices.txt`.
- `InvoSDKItemCatalog.Load()` returns the project's catalog, or the Demo's sample catalog when the
  project has none.

### Changed

- Key tooltips and docs say new sandbox keys start with `ivsdk_test_`. Older `ivsdk_` keys keep
  working and still pass the format check.
- The sandbox console link is now `https://console.invo.network/test`. The old address redirects.
- **The SDK no longer installs TextMeshPro itself.** On 2021.3 and 2022.3 the missing-TextMeshPro
  dialog now opens the Package Manager on `com.unity.textmeshpro` and you install it there.
- **The Demo's sample catalog is now `InvoDemoItemCatalog`**, so it never shadows the project's own
  `InvoSDKItemCatalog`. **Tools > Invo SDK > Item Catalog** creates the project's catalog in
  `Assets/InvoSDK/Resources`, starting from the sample items when the Demo is present. A Demo sample
  imported from 3.1.1 keeps working as it is.
- The Demo's scripts (`InvoCaptureDriver`, `InvoSandboxSmoke`) are in the `InvoSDK.Samples` namespace.

---

## [3.1.1] — 2026-10-12

First Asset Store release.

### Changed

- **Editor menus moved to Tools > Invo SDK** (Settings, Setup Wizard, Item Catalog, Test
  Purchase, Check Player Balance), as the Asset Store requires. The Create > InvoSDK asset menus
  are unchanged.
- **Sandbox keys go into Development builds only.** The build guard now strips sandbox keys and
  the test player from every build without Development Build ticked, as it already did for
  production builds, and `InvoSDKConfig.ActiveSandboxKey` is empty in any release player. A sandbox
  release build without a Game Server URL logs a warning. Tick Development Build to test on devices
  against the sandbox.

### Fixed

- Projects without Unity's Test Framework no longer fail to compile when the package is embedded
  (Asset Store and `.unitypackage` installs): the SDK's test assembly now only compiles when
  `com.unity.test-framework` is installed.

### Added

- `Third-Party Notices.md` for the Inter font (SIL OFL 1.1) and the QR encoder (Project Nayuki, MIT).

### Removed

- The unused static Inter font files and the font download's readme (about 2.7 MB). The SDK uses
  the variable font only.

---

## [3.1.0] — 2026-10-12

The SDK is now a Unity package that supports Unity 2021.3 LTS and newer, with a new
themeable UI, separate Sandbox and Production settings, and the 3.0.0 UI work finished.
Tested on Unity 2021.3.45f2, 2022.3.62f3 and 6000.0.58f2 (see the pull request's test matrix).

### Breaking

- **Install as a package.** The SDK moved from `Assets/InvoSDK` + `Assets/APIManager.cs` to
  `Packages/com.invonetwork.unity-sdk`. Install it by git URL
  (`https://github.com/Invo-Technologies/Invo-unity-sdk.git?path=/Packages/com.invonetwork.unity-sdk#v3.1.0`)
  or from the release's `.unitypackage`. Every file kept its GUID, so scenes and prefabs that
  reference SDK scripts, sprites or prefabs keep working; delete the old copied files first.
  Keep `Assets/InvoSDK/Resources` (your config, catalog and window config).
- **New prefabs replace `MainScene`'s panels.** Use `Runtime/Prefabs/InvoSDKWindow.prefab`
  and `InvoAPI.prefab`. The 3.0 panel components are unchanged, so a custom 3.0 layout still
  works.
- **Production keys are never in the project.** The Production tab has no key fields, and a
  production build fails without a production Game ID or an https Game Server URL. Sandbox
  keys and the test player are stripped from production builds.

### Added

- **Unity 2021.3 / 2022.3 support.** `InvoWebRequest.SendAsync` replaces
  `await req.SendWebRequest()` (2023.1+ only); `InvoDelay` replaces `Task.Delay` in polling
  so it also works on WebGL. Assemblies `InvoSDK.Runtime`, `InvoSDK.Editor`,
  `InvoSDK.Editor.Setup` and `InvoSDK.Tests.Editor`. On 2021.3/2022.3 the SDK offers to add
  `com.unity.textmeshpro` when it is missing.
- **Settings window** (InvoSDK > Settings): Sandbox, Production and Game & display tabs.
  Separate Game IDs per environment, one sandbox key per storefront (Steam, Google Play,
  App Store, PlayStation, Xbox, Nintendo Switch, plus Epic Games Store, Web, Platform),
  a build-target-to-storefront map, Test connection, a SANDBOX watermark for development
  builds, and a one-click migration of 3.0 settings. Requests to your game server carry
  `X-Invo-Storefront` so it can attach that storefront's production key.
- **New UI**, themeable from one `InvoTheme` asset (colours, font, radius, spacing; default
  dark theme and an example light theme), with `InvoThemeProvider` and `InvoThemed`:
  - Store: **Top up** (real-money currency packs through INVO hosted checkout) and
    **Items** (spend the balance), with a live balance.
  - Send: the player's own phone (masked, with Change) instead of a field, recent
    recipients, a game picker with search, review, QR approval and holds.
  - Transfer: the player's own balance between games.
  - Collect: everything waiting for the player, each with Collect; held items greyed.
  - Phone settings: change the player's number; secured accounts confirm through INVO's
    emailed link.
  - uGUI match-code prompt (`InvoEnrollmentPromptPanel`).
  - Gamepad and keyboard navigation (`InvoGamepadFocus`), safe-area insets
    (`InvoSafeArea`), phone-pad and number keyboards on mobile.
- **API:** `GetPlayerDestinationsAsync`, `ChangePlayerPhoneAsync`,
  `CreatePhoneChangeRequestAsync`, `GetPhoneChangeRequestAsync`, `ApplyConfirmedPhone`,
  `PlayerPhoneChanged`, `BalanceChanged` / `LastBalance`, `Storefront`,
  `InvoPhone.MaskShort`, `InvoSDKWindowController`, `InvoTabBar`.
- Demo sample with `InvoCaptureDriver` (`-invoCapture <dir>` saves screenshots of every
  screen), and 17 new EditMode tests (94 in total).
- MIT `LICENSE` (repository root and package).
- Demo sample `InvoSandboxSmoke` (`-invoSmoke <file>`): balance, catalog, one item purchase
  and a send and a transfer up to the QR approval against INVO's sandbox, never approved.

### Changed

- The player-token mint sends `player_phone` and `player_name`, as INVO's docs require, and
  logs `phone_mismatch`.
- The Collect screen has no claim-code form. INVO is retiring claim codes; receivers without
  an account in the game collect through the link INVO emails them.
  `ClaimCurrencyAsync` / `ClaimTransferAsync` remain for existing integrations.
- SMS-era wording removed from the send and transfer panels.

### Fixed

- **No text rendered on Unity 2021.3 / 2022.3:** the Inter font asset had an empty material
  reference, which only Unity 6's TextMeshPro could recover from. Regenerated in 2021.3.
- `InvoDeviceApprovalPanelView` could not be saved in a scene or prefab (its class lived in a
  file with another name), so every `approvalView` field read as missing after a reload.
- The transfer panel never selected a destination when no dropdown was assigned.
- `MainScene` had a real-looking phone number typed into its phone fields.

### Removed

- The unused NuGet restore folders under `Packages/` (third-party .NET packages that the
  SDK never used, about 73 MB) and `packages.config`.
- Third-party game art left in the 3.0 art folder (game icons, key art, a character
  render and mock-up slides that embedded them). The Demo catalog items have plain
  placeholder icons.

---

## [3.0.0] — 2026-10-01

Invo retired SMS verification. Sends and transfers are now approved on the player's
phone with INVO's device approval grant (RFC 8628). Built against `invo-backend-api`
`origin/develop` @ `3c892305` and the `@invonetwork/web-sdk` 3.19 reference client.

> **⚠️ Action required: update your UI.** This release was written and compile-checked
> without the Unity editor. **No scene or prefab was changed.** The send and transfer panels
> have new fields to wire and old SMS widgets to remove. Follow
> [InvoSDK-README.md → Updating your UI for 3.0.0](InvoSDK-README.md#updating-your-ui-for-300).

### Breaking

- **Production builds no longer send the game secret.** Every call that needs
  `X-Game-Secret-Key` goes to the new `InvoSDKConfig.gameServerUrl` as
  `<gameServerUrl>/api/<Invo path>`. Your server attaches the key and forwards the call.
  With no game server, production calls throw `InvoApiException` with
  `SDK_GAME_SERVER_REQUIRED`. Sandbox builds may still use `sdkKey` directly. See
  README → Server-side proxy for the allow-list.
- **The panels' step 3 is a phone approval, not an SMS code.** `SenderCurrencyPanel`
  and `TransferCurrencyPanel` gained `approvalView` and `retryApprovalButton`, and
  `SenderCurrencyPanel` gained `collectPendingButton` and `collectPendingText`. The SMS
  fields are kept only so old prefabs load, and are hidden at runtime.
- `VerifySendSmsAsync`, `VerifyTransferSmsAsync`, `ResendSendPinAsync` and
  `ResendTransferPinAsync` are `[Obsolete]`. The panels no longer call them.
- `InvoApiException.ErrorCode` now reads `code`, then `error_code`, then a bare-token
  `error`. Before, it read `error_code` only, which left every `/api/sdk/*` error code null.
- The send panel's step 4 no longer shows the sender a claim code. A send's code goes to
  the receiver.

### Added

- **QR phone approval.** `InvoDeviceApproval.RunAsync(transactionId, flow)` runs the whole
  approval:
  - begin;
  - a QR on desktop, Steam and consoles, or the system browser on iOS and Android;
  - the RFC 8628 poll, honouring `interval` and `slow_down`;
  - the first-time-phone match-code prompt on the game screen;
  - the settle call that moves the money (`/sdk/{transfers|send}/{id}/approve` or
    `/confirm-receipt` with `device_code`).

  Every stage uses the player token.
- `InvoQrCode` / `InvoQrTexture`: a dependency-free QR encoder (byte mode, versions 1–40).
  It was cross-checked module-for-module against `qrcode-generator` on 391 inputs across
  all versions and error-correction levels.
- `IInvoDeviceApprovalView`, `InvoDeviceApprovalPanelView` (uGUI) and
  `InvoDeviceApprovalOverlay` (IMGUI fallback).
- `InvoApprovalStep` (UI): the shared verification step. It waits out guardian and review
  holds, and reads the transaction status back after any ambiguous settle failure before
  reporting.
- **Receiver collect.** The claim panel's Collect button collects a pending send with
  `send_receipt`, using the receiver's own approval. The claim code is now the fallback.
- **Player session.** `SetActivePlayer` (re-scopes and drops the previous token),
  `GetPlayerTokenAsync` (cached, re-minted early, one automatic retry on
  `401 SDK_TOKEN_*`), `PlayerTokenProvider`, `GameServerRequestDecorator`, and
  `GetPendingActionsAsync`.
- `APIManager` stage methods: `BeginDeviceApprovalAsync`, `PollDeviceApprovalAsync`,
  `ConfirmDeviceEnrollmentAsync`, `SettleDeviceApprovalAsync`. `TRANSACTION_NOT_PENDING`
  maps to `not_pending` with a fail-closed `already_settled`.
- Setup Wizard: a Game Server URL field, and a warning when production has none.
- EditMode tests: QR known-answer and structure, the settled-status allow-list, poll
  pacing, channel choice, and pending-item routing.

### Fixed

- `InvoSDKTestPurchaseWindow` imported `Unity.Plastic.Newtonsoft.Json`, the copy bundled
  inside the Version Control package. Projects without that package failed to compile. It
  now uses `Newtonsoft.Json`.
- `retry_after` holding an ISO timestamp (the passkey-recovery cooldown) no longer hides
  `retry_after_seconds`.

### Hosted approval on mobile (previously unreleased)

- **Hosted approval on mobile.** `InvoHostedApproval.OpenHostedApproval(url)` opens Invo's
  hosted approval page in the system browser (iOS authentication session, Android Custom
  Tabs when `androidx.browser` is present, default browser otherwise; never a WebView) and
  fires `ApprovalPageFinished` when the page returns on `invo-sdk-<gameId>://done`. The
  return carries nothing; the game polls its own server. A foreground return while waiting
  counts as the return, `HasPendingReturn` latches a cold-start return, and `Cancel()` is silent.
- `InvoHostedApproval.ApplyEnrollmentState` / `ShowEnrollmentPrompt` / `ShowEnrollmentFinishing` (not needed on mobile, where app_browser enrolment is auto-confirmed):
  the first-time-phone match-code prompt, drawn on an IMGUI overlay by default or on your own
  `IInvoEnrollmentPromptView`.
- `HostedApprovalHandoff` and `EnrollmentInfo` models; `InvoHostedApprovalCore` pure helpers.
- `InvoHostedApprovalBuildPostprocessor` registers the return scheme in `Info.plist` (and links
  `AuthenticationServices.framework`) and in the Android manifest at build time.
- EditMode tests under `Assets/InvoSDK/Tests/Editor`.

---

## [2.0.0] — 2026-08-21

Audit of the plugin against the live Invo API. Two flows were failing on every
attempt and are now fixed; several call signatures changed as a result.

Major version bump: this release is not source-compatible with 1.0.0. Existing
integrations need the changes in the table below.

### Breaking

Method names and signatures changed. Existing integrations need updating.

| Previous | Current |
|---|---|
| `VerifySmsAsync` | `VerifySendSmsAsync` / `VerifyTransferSmsAsync` |
| `GetAvailableDestinationsAsync` | `GetSendDestinationsAsync` / `GetTransferDestinationsAsync` |
| `ClaimCurrencyAsync(code, name, phone)` | `ClaimCurrencyAsync(code, name, email, phone, playerId?)` |
| `PurchaseItemAsync(email, name, …)` | `PurchaseItemAsync(clientRequestId, email, name, …)`, prices `decimal` |
| `InitiateSendAsync` / `InitiateTransferAsync` | Both take a leading `clientRequestId` |
| `onError: Action<string>` | `onError: Action<InvoApiException>` |

- Transfers and sends use separate endpoints server-side and are not
  interchangeable. The verify and destinations methods are now explicit per flow.
- `client_request_id` is caller-supplied. Mint it once per user intent with
  `APIManager.NewClientRequestId()` and reuse it across retries of that action;
  a fresh id per attempt defeats server-side deduplication.
- `InvoSDKConfig.playerPassword` removed.
- `InvoSDKConfig.asset` is no longer distributed with the repository. Run
  `InvoSDK → Setup Wizard` to create your own.
- Real-money purchases require a checkout-session endpoint on your own server.
  See `InvoSDK-README.md` §2.

### Fixed

- **Cross-game transfers failed at verification.** The panel called the currency-send
  verifier, which filters on transaction type, so every transfer returned 404 with
  funds left reserved until expiry.
- **Currency send claims failed before any lookup.** The claim body used
  `target_player_*` field names and omitted the required `receiver_player_email`.
- **Item purchases failed on comma-decimal locales.** Amounts were serialized with
  the device culture, so `9,99` reached an API that parses `9.99`. All wire values
  now go through `InvoFormat.Amount()`.
- **Phone numbers were silently corrupted.** Input was truncated to 12 digits
  against a 10–15 range, turning valid international numbers into different valid
  numbers and binding claim codes to unreachable phones. A country code was also
  prepended unconditionally. `InvoPhone.Normalize()` now returns strict E.164 or
  null, never a corrupted value.
- **Non-completion responses rendered as success.** `needs_account_selection`
  returns HTTP 200 with nothing credited and was reported as a completed claim.
  All flows branch on the `status` field via `InvoStatus`.
- **A 409 on item purchase was reported as failure.** It signals a replayed request
  whose original succeeded; `InvoApiException.IsDuplicate` now identifies it.
- **429 responses re-enabled the confirm button**, letting players extend their own
  anti-abuse cooldown. The button now honours `RetryAfterSeconds`.
- **The send panel claimed the currency it had just sent**, passing the sender as
  recipient. Claiming moved to its own panel that collects the receiver's details.
- **UI listeners accumulated across panel opens**, so one tap could fire multiple
  requests the server could not deduplicate.
- **Balance displayed `total_balance`**, which includes reserved funds. Now shows
  `available_balance`.
- **Guardian approval (HTTP 202) advanced to the SMS PIN screen** instead of waiting.
- **`verification_method: "in_app"` was ignored**, leaving players waiting for an
  SMS that is suppressed in that mode.
- Balance polling could overlap requests and had no backoff.
- `GameItem.metadata` was typed to reject the API's actual payload.
- Android builds failed to compile against an undefined Android payment class.

### Added

- `InvoApiException` — typed errors carrying `StatusCode`, `ErrorCode`, `ErrorId`,
  `RetryAfterSeconds`, with `IsDuplicate` / `IsRateLimited` / `IsNetworkError`.
  Match on `ErrorCode`, never on message text.
- `InvoFormat` — locale-independent amount formatting and parsing.
- `InvoPhone` — E.164 normalization, validation messaging, and masking.
- `InvoStatus` — constants for the non-completion response states.
- `ClaimTransferAsync`, `ResendSendPinAsync`, `ResendTransferPinAsync`,
  `GetSendStatusAsync`, `GetTransferStatusAsync`.
- `StartBalancePolling()` / `StopBalancePolling()`.
- `InvoSDKConfig.checkoutSessionEndpoint`, with a per-panel override.
- Account-selection picker, guardian and in-app approval waiting states, PIN resend,
  and claim-code display with expiry and copy-to-clipboard.
- Response models now cover the fields the API actually returns, including
  `fees_preview`, `guardian_approval`, `verification_method` and `new_balance`.

### Removed

- The sandbox login and CSRF handshake. Every endpoint authenticates on a single
  `X-Game-Secret-Key` header; the bearer and CSRF headers were never read.
- `SendWithRetryAsync`, which matched status codes against response body text.
- Two placeholder stubs for card payments inside the game. They did nothing.

### Security

- Removed the SDK key from a checkout URL opened in the player's browser.
- Cleared credentials from the distributed config asset and untracked it, along
  with build output whose binary embedded the key.
- Removed `playerPassword`; the endpoint it authenticated against is the developer
  console account table, not player accounts.
- Claim codes are no longer written to `Debug.Log`, which persists to `Player.log`
  and logcat.
- Response bodies are no longer surfaced to players — an error body can contain
  another user's contact details.
- Catalog images require HTTPS and are size-capped.

### Documentation

- `InvoSDK-README.md` rewritten, including **What You Must Wire Yourself**: the
  server-side proxy, hosted checkout, in-app verification and passkeys, cross-game
  claims, phone-share recovery, guardian polling, and uncovered API surfaces.
- `README.md` rewritten against the current API surface.

---

## [1.0.0] — 2025-12-05

Initial public release.
