# Contributing to ShareLink

Thanks for your interest in ShareLink.

## Current status

The project is in its foundation stage. The protocol and architecture are drafts, and platform applications are not yet implemented. Please open an issue before starting a large feature so the design can be discussed first.

## Principles

- Keep the four clients interoperable.
- Follow the shared protocol specification.
- Prefer native platform APIs and maintainable dependencies.
- Do not add cloud services, mandatory accounts, paid SDKs, or subscription requirements to the initial local-transfer scope.
- Never weaken recipient approval, transport authentication, or file validation to make a demo pass.
- Do not claim a platform or feature is supported until it has been tested.

## Pull requests

A pull request should include:
1. A clear problem statement and scope.
2. Tests or reproducible verification steps.
3. Documentation updates for protocol or behavior changes.
4. Platform and OS versions tested.
5. Any known limitations.

## Code quality

Keep changes focused, avoid committing generated build output or secrets, and use descriptive commit messages. Protocol changes must update interoperability test vectors.

## License

By contributing, you agree that your contributions are provided under the repository's MIT License.
