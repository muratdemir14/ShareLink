# ShareLink Architecture

**Status:** Initial architecture proposal. Implementation details may evolve as prototypes expose platform constraints.

## 1. Product boundary

The first release transfers user-selected files between devices on the same local Wi-Fi/LAN. It does not use a cloud relay, account service, or remote upload endpoint.

A device is discoverable only while the user explicitly makes it visible. Visibility ends when the user turns it off, leaves the relevant active screen, or closes the app, subject to platform lifecycle behavior.

Every incoming transfer requires an explicit accept or reject action on the receiving device.

## 2. Platform clients

| Platform | Planned native stack | Discovery API direction |
| --- | --- | --- |
| Android | Kotlin, Jetpack Compose | Android Network Service Discovery (NSD) |
| iOS | Swift, SwiftUI | Bonjour / Network framework |
| macOS | Swift, SwiftUI | Bonjour / Network framework |
| Windows | C#, .NET | A compatible DNS-SD/mDNS implementation |

The exact minimum OS versions and libraries must be selected after a small compatibility prototype. Avoid introducing a paid SDK or a service that requires a subscription.

## 3. Network model

- Discover peers on the local network using a documented DNS-SD service type.
- Advertise only while manual visibility is enabled.
- Establish a direct connection to the selected peer.
- Use an authenticated encrypted transport before sending file contents.
- Use a small control-message channel and a separate streamed binary payload.
- Do not assume that every Wi-Fi router permits peer-to-peer traffic. Client isolation, guest networks, firewalls, and VPNs can block discovery or connections.

The initial prototype is foreground-only. Background transfer behavior will be designed separately for each operating system rather than assumed to work identically.

## 4. Transfer lifecycle

1. The sender enables discovery and finds a visible peer.
2. The sender selects a file using the operating system's file picker.
3. The sender requests a transfer and sends metadata only.
4. The receiver displays the request and explicitly accepts or rejects it.
5. If accepted, both peers establish or confirm the protected transfer session.
6. The sender streams the file in bounded chunks.
7. The receiver writes into an app-controlled destination and computes SHA-256.
8. The receiver reports completion only after size and digest checks pass.

## 5. Shared protocol, native implementations

The `core/protocol/` directory is language-neutral. It contains message definitions, limits, and interoperability test vectors. Each platform implements the same wire behavior using its native language and APIs.

Do not place platform-specific UI or operating-system APIs in the protocol specification.

## 6. Suggested implementation sequence

- Phase 1: protocol parser, message validation, and test vectors.
- Phase 2: local discovery and manual visibility on two platforms.
- Phase 3: secure session establishment and receiver approval.
- Phase 4: chunked file streaming, cancellation, and integrity verification.
- Phase 5: expand to the remaining platforms and test interoperability.
- Phase 6: lifecycle, accessibility, localization, and release hardening.

No phase is considered complete solely because it compiles; it must have repeatable tests.
