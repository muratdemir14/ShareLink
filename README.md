# ShareLink

**Share files directly between Android, iOS, macOS, and Windows devices on the same local Wi-Fi network.**

ShareLink is an open-source, cross-platform file-transfer project. Its first release is designed for direct local-network transfers: no cloud upload, no account, and no internet connection required once devices are on the same network.

> **Project status:** Early development. The repository currently contains project documentation and protocol foundations. The platform applications are not implemented yet.

## Planned features

- Android, iOS, macOS, and Windows applications.
- Send files of any type that the operating system allows the user to select and read.
- Manual device visibility: a device is discoverable only while the user has enabled visibility or is on the relevant send/receive screen.
- Explicit recipient approval for every incoming transfer.
- Direct transfer over the local Wi-Fi network.
- Chunked streaming for large files.
- SHA-256 integrity verification.
- No cloud storage, account, or mandatory internet service.
- Open-source code under the MIT License.

ShareLink does not bypass operating-system permissions. Protected system files and files that an app cannot access cannot be selected for transfer.

## Repository layout

| Directory | Purpose |
| --- | --- |
| `android/` | Android application (planned: Kotlin and Jetpack Compose) |
| `ios/` | iOS application (planned: Swift and SwiftUI) |
| `macos/` | macOS application (planned: Swift and SwiftUI) |
| `windows/` | Windows application (planned: C# and .NET) |
| `core/protocol/` | Platform-neutral protocol specification and test vectors |
| `docs/` | Architecture, security, protocol, and contribution documentation |
| `tests/` | Cross-platform protocol and interoperability test assets |
| `.github/workflows/` | Continuous-integration workflows |

The `core/` directory defines shared behavior and wire formats; it does not force all platforms to use one programming language or runtime.

## First milestone

The first implementation milestone is a foreground-only local-network prototype. It will validate discovery, explicit receive approval, secure connection setup, chunked transfer, and integrity verification before expanding to all four platforms.

## Development principles

1. **Local first:** no cloud relay or file upload in the initial version.
2. **Consent first:** the receiver must approve each incoming transfer.
3. **Least privilege:** request only the operating-system permissions needed for the current feature.
4. **Safe file handling:** treat received content as data; never execute it automatically.
5. **Interoperability:** all platform clients follow the same documented protocol.
6. **Honest status:** planned features are not presented as implemented features.

## Contributing

See [CONTRIBUTING.md](docs/CONTRIBUTING.md), [ARCHITECTURE.md](docs/ARCHITECTURE.md), [PROTOCOL.md](docs/PROTOCOL.md), and [SECURITY.md](docs/SECURITY.md).

## License

ShareLink is licensed under the [MIT License](LICENSE).
