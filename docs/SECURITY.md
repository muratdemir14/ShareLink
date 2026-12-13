# Security Model

ShareLink handles files received from other devices. Security is a core requirement, not a later polish task.

## Required protections

- Encrypt peer connections and authenticate the transfer session before sending file data.
- Do not trust a device merely because it appears in local-network discovery.
- Require explicit recipient approval for every incoming transfer.
- Bind approval to the specific transfer request and its displayed metadata.
- Validate message sizes, state transitions, file lengths, and protocol versions.
- Stream to an app-controlled destination; do not load unbounded file contents into memory.
- Verify the final byte count and SHA-256 digest.
- Treat file names, extensions, and MIME types as untrusted input.
- Prevent path traversal and unintended overwrites.
- Never execute received files automatically.
- Keep discovery metadata minimal and temporary.
- Do not log file contents, secrets, pairing credentials, or sensitive local paths.

## Permissions and privacy

Request local-network and file access permissions only when needed and explain their purpose. Respect each operating system's sandbox and file-picker restrictions. ShareLink cannot access protected files that the operating system does not make available to the app.

## Threats to consider

- A nearby device impersonating another peer.
- A malicious or malformed transfer request.
- Oversized metadata or payloads intended to exhaust memory or storage.
- A crafted filename attempting to escape the destination directory.
- Interrupted writes or disk-full conditions incorrectly reported as successful.
- Unauthorized discovery after the user has disabled visibility.
- Router client isolation, untrusted public Wi-Fi, and hostile local-network peers.

## Before a public release

The pairing and peer-authentication design, TLS certificate validation strategy, key lifecycle, replay resistance, and platform-specific permission behavior must receive a focused security review. Do not ship placeholder authentication or disable certificate validation to make a demo work.

## Reporting a vulnerability

Until a private security contact is configured, do not publish exploit details in an issue. Contact the repository owner through a private channel and provide a concise description and reproduction conditions.
