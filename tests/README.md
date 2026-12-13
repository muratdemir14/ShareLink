# ShareLink Tests

Cross-platform tests will verify protocol compatibility and end-to-end transfer behavior.

Planned suites:
- protocol message parsing and validation;
- discovery visibility lifecycle;
- transfer state machine and receiver approval;
- chunk boundaries and large-file streaming;
- cancellation and interrupted connections;
- SHA-256 and byte-count verification;
- safe filename and destination handling;
- interoperability between each supported platform pair.

A platform is not considered supported until its tests pass against at least one other platform implementation.
