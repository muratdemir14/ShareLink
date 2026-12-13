# ShareLink LAN Transfer Protocol v1

This document is the interoperability contract for Android, iOS, macOS and Windows.
An implementation is not considered complete merely because it displays a device or transfer UI.

## 1. Network model

- Transfers stay on the sender and receiver's local network. No account, relay, cloud storage or external upload is used.
- Discovery is opt-in. A device MUST NOT advertise itself while visibility is disabled.
- Discovery uses UDP IPv4 broadcast on port `45872`. A beacon is UTF-8 JSON followed by a newline:
  ```json
  {"protocol":"sharelink/1","id":"<random-device-id>","name":"<display-name>","kind":"android|ios|macos|windows","port":45873,"expiresIn":6}
  ```
- Visible devices send a beacon every 2 seconds. Receivers discard stale entries after 6 seconds.
- The TCP service listens on the advertised port (default `45873`). Implementations must bind only to active LAN interfaces and stop advertising immediately when visibility is disabled.

## 2. HTTP API

All endpoints are rooted at `http://<device-address>:45873/v1`.

### Device information

`GET /info` returns:
```json
{"protocol":"sharelink/1","id":"<device-id>","name":"<display-name>","kind":"windows","version":"1.0.0","maxFileBytes":null}
```

### Create an incoming offer

`POST /offers` with JSON:
```json
{"senderId":"<device-id>","senderName":"<display-name>","fileName":"report.pdf","size":12345,"sha256":"<64 lowercase hex characters>","mimeType":"application/pdf"}
```

The receiver MUST validate the metadata and show an approval prompt before accepting file bytes. The response is `202 Accepted`:
```json
{"offerId":"<unguessable-random-id>","state":"pending"}
```

### Poll offer state

`GET /offers/{offerId}` returns one of `pending`, `accepted`, `rejected`, or `expired`.
Offers expire after 120 seconds. Offer identifiers must be cryptographically random and unguessable.

### Decide an offer

`POST /offers/{offerId}/decision`:
```json
{"decision":"accept"}
```
or
```json
{"decision":"reject"}
```

A decision can be made only once. A rejected or expired offer MUST NOT accept content.

### Upload accepted content

`PUT /offers/{offerId}/content` streams the raw file bytes with a matching `Content-Length`.
The receiver MUST:
1. Accept content only after an explicit user approval.
2. Stream to a temporary file; never buffer the entire file in memory.
3. Enforce available-space and configured size limits.
4. Verify the byte count and SHA-256 digest from the offer.
5. Sanitize the display filename and let the user choose or confirm the destination.
6. Atomically move the verified temporary file into the destination.
7. Report completion only after the final file is safely written.

The sender polls the offer until accepted, uploads once, and treats a non-success response as a failed transfer. A transfer can never silently overwrite an existing file.

## 3. Security and privacy requirements

- Visibility is off by default and is session-scoped unless the user explicitly chooses otherwise.
- Every incoming offer requires an explicit accept/reject action. No auto-accept mode is part of v1.
- Bind discovery and transfer sockets to LAN interfaces; do not expose the service to the public internet.
- Validate all JSON fields, lengths, identifiers and state transitions. Reject path separators and path traversal in filenames.
- Use a cryptographically secure random generator for device IDs, offer IDs and any pairing secrets.
- Do not log file contents, pairing secrets, or full local paths.
- Stop discovery and the listener when visibility is turned off or the app/service is stopped.
- Platforms that suspend background execution must use their supported foreground/background transfer mechanism and explain any OS restrictions to the user.

## 4. Transfer history

Each platform stores a local history entry containing direction, peer display name, safe display filename, byte count, timestamp and final status. History is local to the device and can be cleared by the user. It must not contain file contents.

## 5. Definition of done

A platform is complete only when automated or documented device tests demonstrate:
- Discovery appears only while visibility is enabled and disappears after it is disabled.
- A device can send any user-selected file type without an app-specific extension allowlist.
- The receiver sees an incoming approval prompt before bytes are transferred.
- Accept, reject, timeout, sender cancellation, network loss and insufficient storage are handled.
- Large files are streamed without loading them entirely into memory.
- SHA-256 and byte-count verification reject corrupted or truncated transfers.
- A completed receive produces a system notification when supported, including when the app is not foregrounded.
- Android, iOS, macOS and Windows can transfer files to one another using this same protocol.
