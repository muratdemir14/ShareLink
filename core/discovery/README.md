# Discovery Contract

Platform-specific discovery adapters will live in their respective application projects. This directory records shared discovery behavior.

Initial direction:
- DNS-SD/mDNS on the local network;
- one documented service type and versioned TXT attributes;
- publish only while manual visibility is active;
- withdraw the service immediately when visibility ends;
- do not treat discovery as peer authentication.

The exact service type and TXT keys will be finalized alongside the first working prototype.
