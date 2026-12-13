# Transfer Contract

All clients must support:
- opaque file bytes with no extension allowlist;
- bounded streaming rather than whole-file buffering;
- explicit receiver approval;
- cancellation and failure reporting;
- byte-count validation;
- SHA-256 integrity verification;
- safe destination naming and no automatic execution.

Platform-specific file picker and storage APIs belong in the native application projects.
