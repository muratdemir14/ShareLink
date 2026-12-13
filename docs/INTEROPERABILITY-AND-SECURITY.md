# ShareLink interoperability and security validation

Version: 1.0.0

This document is the release gate for real device-to-device transfers. A successful platform build is not evidence of cross-platform interoperability.

## Required platform matrix

Run every sender/receiver direction on the same Wi-Fi network:

| Sender | Receiver | Required |
|---|---|---|
| Android | Android, iOS, macOS, Windows | Yes |
| iOS | Android, iOS, macOS, Windows | Yes |
| macOS | Android, iOS, macOS, Windows | Yes |
| Windows | Android, iOS, macOS, Windows | Yes |

For every pair, test one small file, a multi-megabyte file, a large file, a filename containing Unicode, and a file with a duplicate name.

## Protocol acceptance criteria

- A device is discoverable only while the user has manually enabled visibility.
- Discovery stops immediately when visibility is disabled or the app exits.
- The receiver displays sender identity, filename, and size before accepting.
- No content is uploaded before explicit receiver approval.
- The receiver writes to a temporary file and only publishes it after the declared size and SHA-256 digest match.
- Reject path traversal, invalid names, oversized metadata, expired offers, duplicate offer IDs, and unexpected HTTP methods.
- Cancellation and network loss remove partial files and mark the transfer failed.
- Progress reports must be monotonic and end at 100% only after verification.
- Completed transfers are recorded locally; history must not expose file contents.

## Security release gate

The current HTTP LAN transport must be treated as trusted-network-only until authenticated encryption is implemented. SHA-256 detects accidental or malicious content changes only when the expected digest itself is trusted; it does not encrypt traffic or authenticate the sender.

Before public release, implement and test:
1. A per-session random pairing secret exchanged after an explicit receiver approval.
2. Authenticated encryption for offer polling and file content (TLS with certificate/public-key pinning or an equivalently reviewed authenticated channel).
3. Replay protection and short-lived, single-use offer tokens.
4. Strict request size limits, timeouts, and rate limits.
5. Safe destination handling and atomic file finalization.

Never silently fall back from an authenticated connection to plaintext HTTP.

## Release evidence

Attach CI results for all platform builds and a device-test report containing OS versions, device models, transfer sizes, SHA-256 verification results, cancellation results, and screenshots/log excerpts with private network addresses and filenames redacted.

Do not mark the 1.0.0 cross-platform release complete until all matrix cells and security gates pass.
