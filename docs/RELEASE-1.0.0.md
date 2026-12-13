# ShareLink 1.0.0 Release Scope

The product version is set to **1.0.0** across the four planned clients. This is a target version, not a statement that the product is release-ready.

## Design system

- Custom ShareLink visual identity; no Material Design application UI.
- One ShareLink brand mark shared by app icon, navigation header, and about/settings surfaces.
- Platform-appropriate device glyphs in the Devices view: Android, iPhone/iPad, Mac, and Windows PC.
- Consistent feature icon language and blue accent `#1A73E8`.
- Native platform conventions may be used for accessibility and system integration without adopting a Material UI.

## Transfer requirements

- Any user-accessible file type; no extension allowlist.
- Preserve file bytes and display filename.
- Bounded streaming, cancellation, progress, and SHA-256 verification.
- Receiver approval for every incoming transfer.
- Local Wi-Fi only for the initial product scope; no cloud storage or account.

## Manual visibility

A device is discoverable only while the user explicitly enables visibility or remains in the active send/receive flow. Turning visibility off must withdraw discovery. App lifecycle behavior is platform-specific and must be tested.

## Completion notifications

- Android: notification permission and a user-enabled foreground service are required for reliable active receiving while the UI is not visible. Android may stop work under force-stop or restricted battery conditions.
- Windows and macOS: a user-enabled background helper/agent can support receiving and native completion notifications.
- iOS: iOS does not provide a general-purpose always-on local TCP listener for an app that has been terminated. Without a relay/push service, background receipt cannot be guaranteed. The UI must state this limitation honestly; do not claim otherwise.

A completion notification must be emitted only after the destination file is fully written and verified.
