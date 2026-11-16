# Invo SDK for Unity

In-game currency for Unity: a store (top up with real money, spend on items), player-to-player
sends and cross-game transfers approved on the player's phone, collecting what was sent to you,
and phone-number changes, with a themeable drop-in UI.

**Requirements:** Unity 2022.3 LTS or newer (tested on 2022.3 and 6000.0; also works on 2021.3).
Windows, macOS, Linux, Android, iOS, WebGL and consoles.

The full guide (configuration, API reference, error handling, server-side proxy, security) is
`Documentation/Guide.md` in this folder. Online documentation: https://docs.invo.network/docs/unity-sdk.

## What is in this folder

Everything the SDK installs is under `Assets/InvoSDK`:

| Folder | Contents |
|---|---|
| `Runtime/` | `APIManager`, models, phone approval, QR encoder, UI components, themes and prefabs (assembly `InvoSDK.Runtime`) |
| `Editor/` | Settings window, build guard, mobile return-scheme postprocessor and test windows (assembly `InvoSDK.Editor`) |
| `Plugins/iOS/` | The native bridge that opens INVO's approval page on iOS |
| `Demo/` | A demo scene with sample items. Optional: delete this folder whenever you like. |
| `Documentation/` | The full guide |
| `Resources/` | **Yours.** The SDK creates it for your settings and item catalog. It is not part of the SDK, so updating the SDK never overwrites it. |

## Install

Import the package from the Asset Store (**Window > Package Manager > My Assets > Invo SDK**).
Unity installs the packages the SDK depends on with it: `com.unity.nuget.newtonsoft-json`,
`com.unity.ugui` and TextMeshPro.

**TextMeshPro.** On 2022.3 it is the separate `com.unity.textmeshpro` package, which Unity adds
during the import. On Unity 6 it is part of `com.unity.ugui`. Import
**Window > TextMeshPro > Import TMP Essential Resources** if Unity asks. If TextMeshPro is ever
removed from the project, the SDK tells you and offers to open the Package Manager so you can
install it again.

**Input.** The prefabs contain no EventSystem, so they work with either input backend. Add one
EventSystem whose module matches **Project Settings > Player > Active Input Handling**:
`StandaloneInputModule` for the Input Manager, `InputSystemUIInputModule` for the Input System
package, either for Both.

**Do not install the SDK twice.** If the project already has the SDK as a Package Manager package
(`com.invonetwork.unity-sdk`, from the git URL), remove that package before importing this one.

## Set up

1. **Tools > Invo SDK > Settings.**
   - **Sandbox tab:** your sandbox Game ID and one sandbox key per storefront you sell on.
     Only Play Mode and Development builds use these keys; every other build is stripped of them.
   - **Production tab:** your production Game ID, your Game Server URL and your checkout endpoint.
     There are no key fields: a key must never go into a Unity build. Your server holds one
     production key per storefront and receives the storefront in `X-Invo-Storefront`.
   - A production build fails until both are set, and never contains a sandbox key or the test player.
2. Drag `Runtime/Prefabs/InvoAPI.prefab` and `Runtime/Prefabs/InvoSDKWindow.prefab` into your
   first scene, plus an EventSystem.
3. Open the window from your own button: `InvoSDKWindowController.Instance.Open("Store")`
   (or `"Sender"`, `"Transfer"`, `"Collect"`, `"Phone"`).
4. On login: `APIManager.Instance.SetActivePlayer(email, name, phone)`.

An INVO developer account is required to get a Game ID and keys: https://console.invo.network.
The sandbox is free to use.

## Demo

Open `Demo/InvoDemo.unity` and press Play. It has `InvoAPI`, `InvoSDKWindow` and an EventSystem,
and shows sample items from `Demo/Resources/InvoDemoItemCatalog`.

- **Your own items:** **Tools > Invo SDK > Item Catalog** creates
  `Assets/InvoSDK/Resources/InvoSDKItemCatalog`, starting from the sample items. From then on the
  SDK uses your catalog and ignores the demo's.
- **Before you ship:** delete `Assets/InvoSDK/Demo`. Nothing else depends on it.
- `InvoCaptureDriver` and `InvoSandboxSmoke` in the demo scene do nothing unless the player is
  started with `-invoCapture <folder>` or `-invoSmoke <file>`.

## Prefabs

| Prefab | What it is |
|---|---|
| `InvoAPI` | `APIManager`, the singleton every panel talks to. One per game. |
| `InvoSDKWindow` | The window: tabs, panels, match-code prompt, SANDBOX watermark, safe area. |
| `Panels/StorePanel` | **Top up** (real-money packs through INVO hosted checkout) and **Items** (spend the balance). |
| `Panels/SendPanel` | Send to a phone: own phone, recent recipients, game picker, review, QR approval. |
| `Panels/TransferPanel` | Move the player's own balance to another game. |
| `Panels/CollectPanel` | Everything waiting for the player, each with Collect. |
| `Panels/PhonePanel` | Change the player's phone number. |
| `Components/*` | Item, pack, featured-pack and deal cards. |

## Make it yours

- **Theme:** duplicate `Runtime/Resources/InvoDefaultTheme`, change colours, font, corner radius
  and spacing, and assign it to `InvoThemeProvider` on the window root. Everything restyles live,
  without touching the prefabs. `InvoLightTheme` is an example. Swap at runtime by setting
  `InvoThemeProvider.theme`.
- **Layout:** make prefab variants and move things around; the panels find their parts through
  serialized fields, not names.
- **Your own UI:** the panels are components with public fields, and the approval and match-code
  screens have interfaces (`IInvoDeviceApprovalView`, `IInvoEnrollmentPromptView`), so you can
  drive the SDK from UI you build yourself.

## Platforms

- Desktop and consoles show a QR that the player scans with their phone; phones open INVO's page
  in the system browser.
- The UI supports gamepads and keyboards (`InvoGamepadFocus`), safe areas (`InvoSafeArea`) and
  phone-pad and number keyboards.
- WebGL is supported; polling uses `InvoDelay`, which does not depend on threads.

## Updating

Import the new version over the old one. Your settings and catalog in `Assets/InvoSDK/Resources`
are not part of the package and are left alone. If the release notes say files were removed,
delete every folder in `Assets/InvoSDK` except `Resources` before importing.

## Support and licences

- Technical issues: support@invo.network. Quote `InvoApiException.ErrorId`.
- The SDK is provided under the Unity Asset Store End User License Agreement.
- It uses the Inter font under the SIL Open Font License 1.1 and code based on Project
  Nayuki's QR Code generator under the MIT License; see `Third-Party Notices.txt`.
