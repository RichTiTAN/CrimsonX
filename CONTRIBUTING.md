# Contributing to CrimsonX

Thanks for wanting to help. CrimsonX is source available, not open source, so a
few rules apply before code can be accepted.

## Reporting bugs

Open an issue with:

- what you did, what happened, and what you expected instead
- the CrimsonX version (see `version.json` or the app's About row)
- your OS and desktop, the connection mode (VPN / Proxy), and whether the
  problem also happens with **Clear Proxy Mode**
- the relevant lines from the app's log

## Security issues

Do not open a public issue. See [SECURITY.md](SECURITY.md).

## Sending changes

The source is licensed under the PolyForm Strict License 1.0.0, which does not
permit making changes or new works based on the software. A pull request
therefore cannot be accepted on the licence alone.

If you want to contribute code, write to **CrimsonVPN.Support@proton.me** first
and describe the change. Anything accepted is licensed to the project owner on
terms that allow relicensing, so a contribution cannot hold the project's
licensing hostage later.

## Building and testing

You need the .NET 10 SDK.

```
copy Services\AppSecrets.cs.example Services\AppSecrets.cs
```

Fill in your own worker URLs, `WorkerDomainKeyword`, and a fresh 32-byte cache
key plus 16-byte IV, then:

```
dotnet restore CrimsonX.csproj
dotnet build CrimsonX.csproj -c Release
dotnet test CrimsonX.Tests\CrimsonX.Tests.csproj -c Release
```

Publish a single-file Release build with `dotnet publish CrimsonX.csproj -c Release
-p:PublishProfile=FolderProfile` (x64) or `FolderProfile-arm64` (arm64), then place
the engine binaries under `Data` next to `CrimsonX.exe`.

The proxy engines (Xray, sing-box, amnezia-box, aether, crimsonipsec, usque-headless) are not in
the repository. The app builds and starts without them, but cannot tunnel.

Please keep the existing header block in every source file, match the style of
the surrounding code, and avoid new dependencies unless they are really needed:
each one has to ship a licence text in `Licenses/` and a line in
`THIRD-PARTY-NOTICES.txt`.

Contact: **CrimsonVPN.Support@proton.me**
