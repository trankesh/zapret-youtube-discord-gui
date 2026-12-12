# Corresponding sources and provenance

The release's `Zapret-Desktop-<version>-third-party-sources.zip` supplies the source
archives below alongside the GUI EXE/ZIP, without charge. `prepare-third-party-sources.ps1`
fetches the original archives and verifies pinned SHA-256 values before packaging.
No downloaded source or binary is executed by this script.

### Service catalog

The original `assets/routes/*.txt` files come from [NetZapret](https://github.com/RixyPow/netzapret/tree/65ebe2bca56b9aada6e0f0b88856e676dc319d29/config/lists).
The expanded `assets/routes/catalog.tsv` incorporates selected domain suffixes from
[NetZapret](https://github.com/RixyPow/netzapret/tree/6fc3421c2c5790decde53259371edef559279704/config/lists)
and [v2fly/domain-list-community](https://github.com/v2fly/domain-list-community/tree/51adeaf86cb21c3a32963d9f4a42e2e3d29f7f9c/data).
The GUI ships a curated snapshot with additional domains, duplicate removal and local search aliases.
Each category heading is followed by tab-separated names, aliases and domain lists.
A leading `*` marks a popular service and `@name` includes the bundled `name.txt` list.
The GUI reads the catalog offline and applies only the rules the user selects.

### Embedded VPN engines

The GUI extracts the unmodified upstream executables for Windows amd64. The source bundle includes the corresponding tagged GitHub source archives.

* [sing-box 1.14.9](https://github.com/SagerNet/sing-box/releases/tag/v1.14.9), GPL-3.0-or-later. SHA-256 of sing-box.exe is `3B05BED4DCBFCAF2CEA3DE786486D8BCC0354582B104A31DB67C3A7C27FF9B2C`. [Source](https://codeload.github.com/SagerNet/sing-box/tar.gz/refs/tags/v1.14.9).
* [Xray-core 26.11.9](https://github.com/XTLS/Xray-core/releases/tag/v26.11.9), MPL-2.0. SHA-256 of xray.exe is `1CA7A2CF61BA2C5D20B21A80D405B57933939751081CB289F07BD8DDF7CC3185`. [Source](https://codeload.github.com/XTLS/Xray-core/tar.gz/refs/tags/v26.11.9).
* [YamlDotNet 16.3.0](https://www.nuget.org/packages/YamlDotNet/16.3.0) net47 assembly, MIT. [Country flags](https://flagpedia.net/download/icons) are from the public-domain 80px PNG collection.

| Component | Source archive | SHA-256 |
| --- | --- | --- |
| WinDivert 2.2.2 | https://api.github.com/repos/basil00/WinDivert/tarball/v2.2.2 (commit `1789526ecfb9ff5397c94f9f54c1a3dc2fb60440`) | `b26a67dd9f58a899db1aa5b47a467c0efb98cf0d6cf357ec46c1198c260ccd7f` |
| Cygwin 3.4.10-1 | https://ftp.cvut.cz/mirrors/cygwin.com/x86_64/release/cygwin/cygwin-3.4.10-1-src.tar.xz | `ac70af0d4e644732f74946f55f7bafe010bab9b9da39a9327c3f0367f1fa43a2` |

The Cygwin source package includes its `cygwin.cygport` recipe and the complete
`newlib-cygwin-3.4.10.tar.bz2` source tarball, including their component notices.
WinDivert's archive includes driver/DLL sources, project files, build instructions
and its upstream LICENSE. See those archives for their respective build processes.
The GUI launches winws separately and does not link to the native DLLs itself.
You may use a separately built, compatible external Flowseal bundle in the GUI;
there is no requirement to use the embedded native binaries.

## Matching the distributed binaries

Compared without executing the files during release preparation:

- Flowseal's `cygwin1.dll` exactly matches `usr/bin/cygwin1.dll` from the publisher's
  `cygwin-3.4.10-1.tar.xz` package hosted on the same Cygwin mirror.
- Flowseal's x64 `WinDivert64.sys` matches the official
  [WinDivert-2.2.2-A.zip](https://github.com/basil00/WinDivert/releases/download/v2.2.2/WinDivert-2.2.2-A.zip).
  Compared with the official x64 DLL, Flowseal 2.0.0's `WinDivert.dll` differs
  at PE header offsets `0xd8` and `0xde`. The latter enables Dynamic Base.
  The [Zapret 2 build workflow](https://github.com/bol-van/zapret2/blob/a1adf7b868e65c8a77aab608c8bbd9ec8b30a256/.github/workflows/build.yml#L485)
  documents the packaging command `peflags --dynamicbase=true output/WinDivert.dll`.
- The embedded Flowseal 2.0.0 archive is unmodified and hash-pinned. Binary hashes
  are recorded in [the bundle notice](../assets/bundle/NOTICE.md).

This is a comparison to the publishers' binary packages and identification of
corresponding upstream sources, not a claim of a bit-for-bit reproducible local
build of the native components. The original WinDivert driver signature remains intact.

Original projects: [WinDivert / basil00](https://github.com/basil00/WinDivert),
[Cygwin](https://cygwin.com/licensing.html),
[zapret / bol-van](https://github.com/bol-van/zapret),
[Windows bundle / bol-van](https://github.com/bol-van/zapret-win-bundle),
[Flowseal](https://github.com/Flowseal/zapret-discord-youtube).
