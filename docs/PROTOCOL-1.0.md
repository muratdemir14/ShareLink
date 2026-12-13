# ShareLink LAN Protocol 1.0

This document records the interoperable transport contract for ShareLink clients.

## Discovery

- UDP broadcast destination: `255.255.255.255:45872`
- Beacon interval: 2 seconds; clients should expire a peer after 6 seconds.
- UTF-8 JSON fields: `protocol` (must equal `sharelink/1`), `id`, `name`, `kind`, `port`, `expiresIn`.
- A device is discoverable only while the user has enabled visibility for the current session.

## HTTP transfer service

- TCP service port: `45873`.
- `GET /v1/info` returns protocol, id, name, kind and version.
- `POST /v1/offers` accepts JSON `senderName`, `fileName`, `size`, `sha256`, and optional `mimeType`; returns HTTP 202 with `offerId`.
- `GET /v1/offers/{offerId}` returns `pending`, `accepted`, `rejected` or `expired`.
- `POST /v1/offers/{offerId}/decision` with `{"decision":"accept"}` or `{"decision":"reject"}` records explicit receiver consent.
- `PUT /v1/offers/{offerId}/content` streams the exact declared number of bytes. Receiver verifies SHA-256 before publishing the file and returns HTTP 201 only after successful finalization.

## Security requirements

- Never send file bytes before explicit receiver acceptance.
- Validate the filename as a basename; never trust a sender-supplied path.
- Enforce the declared byte length and verify SHA-256 before moving the temporary file into the completed-files area.
- Expire unanswered offers after 120 seconds.
- Bind visibility and listening sockets to the user-controlled visibility session.
- Plain LAN HTTP is not authenticated or encrypted. A production release must add authenticated key agreement and an encrypted transport (TLS or an equivalent Noise-based channel) before describing transfers as secure. SHA-256 detects corruption; it does not authenticate peers or encrypt content.

## Implementation status / known interoperability boundary

Android and Apple transfer engines currently expose the HTTP endpoints above. The Windows receiver currently implements a newline-delimited TCP offer protocol instead of these HTTP routes. Therefore Windows is not yet wire-compatible with Android/iOS/macOS; do not claim universal cross-platform transfers until Windows is migrated and device-to-device tests pass.

## Required interoperability tests

Test every directed pair: Android, Windows, iOS, macOS as sender and receiver. Cover accept, reject, timeout, zero-byte file, large file, duplicate filename, interrupted transfer, corrupted digest, hidden-device discovery, and visibility stop. Record OS version, app build, result, and transfer duration.
