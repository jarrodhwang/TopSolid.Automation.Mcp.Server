# Startup license verification — 0.5.17

Studio opens its main window only after the connected TopSolid application confirms the required license validity. This happens before constructing the chat/Developer window or starting AI model discovery. A compact native progress dialog appears during the check; the total startup query has a 30-second deadline. Cancellation cannot reopen the main window when a late reply arrives.

An invalid license shows the license dialog with **Close Studio**. If the host is unavailable, Studio first opens the separate **TopSolid connection** dialog so the local or remote target can be configured and retried. An unsupported/old MCP server, malformed response or timeout shows **The license could not be verified** and keeps the same recovery path. TopSolid must already be ready in the same Windows session. The check does not start/stop TopSolid, change license allocation, modify CAD documents or submit an AI request. A successful check hands the existing MCP connection to the main window; it does not launch a second helper.

## License details

Open the main toolbar's connection-status icon, then **TopSolid licenses / TopSolid 라이선스**. The compact dialog shows the startup snapshot, verification result, active status and expiry date when the API provides one. It does not expose module names, users, owners, types or other license implementation details. The shared light/dark/custom TopSolid chrome and English/Korean resources apply.

The official `GetActveLicenses()` spelling is intentional. The connected host can return product-package metadata separately from the required license validity result. Studio uses the dedicated validity result for startup and uses optional package metadata only when an expiry date is available for the compact status dialog; it does not expose the underlying license selection or implementation details.

A missing expiration date means **No expiration date provided**, not perpetual. The active status and date do not replace TopSolid's authoritative required-license decision. Failures to obtain optional metadata do not overturn a successful required-license check. Startup diagnostics record allow/deny/unverified only, without license users or owners.

The server exposes read-only `topsolid/licenseStatus` version 1, independent of model dispatch and pagination. The existing `topsolid_list_active_licenses` tool additionally returns expiry, license user/owner and module validity. No new model-visible tools or write permissions are introduced.

## Try it

1. With a ready, licensed TopSolid session, start the 0.5.17 Studio bundle. Expect a brief license check followed by the main window.
2. Open **Connection status → TopSolid licenses**. Check the compact active status and expiry date display.
3. Chat: **현재 TopSolid 라이선스의 만료일과 활성 상태를 보여 줘.** / **Show my active TopSolid license expiry date and active status.**
4. For an unavailable-host check, first finish/save work and close TopSolid normally, then start Studio. Expect an unverified-license explanation and no main/Developer window. Reopen TopSolid before using Studio again.

Invalid, expired, missing, wrong-module, malformed, cancelled and timed-out lookup cases are exercised with fixtures; testing does not revoke, deactivate or alter a real license.

## Validation and limits

Debug and Release builds, 41 application test groups, 15,267 offline server checks, 2,095 protocol checks and WPF license/dialog fixtures passed. The exact configured Debug server was queried live: TopSolid 7.20.400.107 confirmed the required license validity and returned package metadata entries. UI captures cover checking, valid/invalid/unavailable, packaged entitlements, light/dark and English/Korean, and were visually inspected. These are offscreen WPF renders; an actual expired-license installation and manual multi-monitor/DPI startup were not exercised. The license-status dialog shows the startup snapshot, not continuous license monitoring.

Primary SDK references, also preserved in the repository's official API corpus:

- [IApplication.IsLicenseValid](https://help.topsolid.com/7.20/en/TopSolid'Automation/api/kernel/TopSolid.Kernel.Automating.IApplication.IsLicenseValid.html)
- [ILicenses.GetActveLicenses](https://help.topsolid.com/7.20/en/TopSolid'Automation/api/kernel/TopSolid.Kernel.Automating.ILicenses.GetActveLicenses.html)
- [License fields](https://help.topsolid.com/7.20/en/TopSolid'Automation/api/kernel/TopSolid.Kernel.Automating.License.html)
