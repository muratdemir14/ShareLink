# Protocol Core

This directory contains language-neutral protocol material shared by all ShareLink clients.

It is not a single compiled library. Android, Apple platforms, and Windows may use different languages and native APIs while implementing the same documented wire format.

Planned contents:
- versioned message schema;
- protocol constants and size limits;
- discovery service contract;
- transfer state definitions;
- interoperability test vectors.

See [the protocol draft](../../docs/PROTOCOL.md).
