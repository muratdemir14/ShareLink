# ShareLink Wire Protocol

**Status:** Draft v0.1. This document is a starting contract, not a claim that clients already implement it.

## 1. Transport

- Discovery: DNS-SD/mDNS on the local network.
- Control channel: length-prefixed UTF-8 JSON messages over an authenticated encrypted connection.
- Payload channel: binary file bytes streamed in bounded chunks over the protected session.
- All integer lengths are unsigned and network-byte-order where encoded outside JSON.
- Implementations must reject malformed, oversized, unexpected, or out-of-state messages.

The concrete TLS identity and pairing design must be reviewed and finalized before the first public transfer implementation. Do not silently accept unauthenticated peers.

## 2. Discovery advertisement

The service advertisement should expose only the minimum connection information needed to contact the device, such as a protocol version and listening port. It must not expose file names, file contents, account identifiers, or a permanent device identifier.

A device must withdraw its advertisement when manual visibility is disabled.

## 3. Control messages

Each JSON control message includes:
- `version`: protocol version string.
- `type`: message type.
- `transferId`: random identifier scoped to one transfer.
- `payload`: type-specific object.

Initial message types:

| Type | Purpose |
| --- | --- |
| `DEVICE_INFO` | Exchange temporary display name and supported protocol versions after connection |
| `TRANSFER_REQUEST` | Ask the receiver to accept a file transfer |
| `TRANSFER_ACCEPT` | Receiver explicitly approves the request |
| `TRANSFER_REJECT` | Receiver declines the request |
| `TRANSFER_START` | Confirm transfer metadata and negotiated chunk parameters |
| `TRANSFER_PROGRESS` | Report bounded progress information |
| `TRANSFER_COMPLETE` | Report verified completion |
| `TRANSFER_CANCEL` | Cancel an active transfer |

## 4. File metadata

A transfer request may contain:
- original display filename (untrusted input);
- file size in bytes;
- optional MIME type (untrusted hint);
- expected SHA-256 digest;
- selected protocol version.

File extensions and MIME types must not be used as an allowlist. Treat payloads as opaque bytes. Preserve the original filename for display, but generate a safe destination name and prevent path traversal, absolute paths, reserved names, and overwrite surprises.

The receiver must not execute, preview, or automatically open received content.

## 5. Chunking and integrity

- Stream files in bounded chunks; never require loading the entire file into memory.
- The initial implementation should choose and document a conservative maximum chunk size.
- Track the total bytes received and reject data beyond the declared file size.
- Compute SHA-256 while receiving and compare it with the expected digest.
- Mark a transfer complete only when byte count and digest both match.
- Handle cancellation, disconnects, disk-full conditions, and write failures without reporting success.

## 6. State machine

A transfer moves through explicit states:

`REQUESTED -> ACCEPTED -> TRANSFERRING -> VERIFYING -> COMPLETED`

Alternative terminal states include `REJECTED`, `CANCELLED`, and `FAILED`.

A receiver must not enter `TRANSFERRING` before explicit acceptance. Duplicate or out-of-order messages must not bypass this rule.

## 7. Compatibility

Unknown optional fields may be ignored only where the version rules permit it. Unknown message types, unsupported major versions, invalid lengths, and invalid state transitions must be rejected safely.

Protocol changes require updated test vectors and cross-platform interoperability tests.
