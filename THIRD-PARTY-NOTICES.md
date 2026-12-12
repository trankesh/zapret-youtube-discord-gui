# Third-party components and acknowledgements

The MIT license in LICENSE covers Zapret Desktop's own GUI code. It does not
replace the licenses of the components below. Original copyright notices remain
with their authors. The standalone EXE embeds the GUI license and component
notices; the full ZIP also supplies readable copies.

| Component | Author / team | License / notices | Original project |
| --- | --- | --- | --- |
| Flowseal configuration bundle 2.0.0 | Flowseal, bol-van and contributors | MIT; `assets/bundle/LICENSE-Flowseal.txt` (`LICENSE-Flowseal.txt` in distribution) | https://github.com/Flowseal/zapret-discord-youtube |
| Zapret 2 / winws2 | bol-van and contributors | MIT; original notices are retained in the Flowseal license | https://github.com/bol-van/zapret2 |
| sing-box 1.14.9 | nekohasekai and SagerNet contributors | GPL-3.0-or-later, `licenses/sing-box-LICENSE.txt` and `licenses/GPL-3.0.txt`. Unmodified Windows amd64 standalone executable. | https://github.com/SagerNet/sing-box/tree/v1.14.9 |
| Xray-core 26.11.9 | Project X and contributors | MPL-2.0, `licenses/Xray-MPL-2.0.txt`. Unmodified Windows x64 standalone executable. | https://github.com/XTLS/Xray-core/tree/v26.11.9 |
| YamlDotNet 16.3.0 | Antoine Aubry and contributors | MIT, `licenses/YamlDotNet-MIT.txt`. NuGet net47 assembly. | https://github.com/aaubry/YamlDotNet/tree/v16.3.0 |
| Country flags | Flagpedia / FlagCDN | Public domain, PNG images from https://flagcdn.com/w80.zip | https://flagpedia.net/download/icons |
| PT Root UI VF | Paratype Inc / Paratype Ltd | SIL Open Font License 1.1; Reserved Font Name PT Root UI; `assets/fonts/OFL.txt` (`OFL.txt` in distribution) | https://www.paratype.com/fonts/pt/pt-root-ui |
| WinDivert.dll / WinDivert64.sys | basil00 and contributors | LGPLv3 or GPLv2 at the recipient's choice; `licenses/WinDivert-LICENSE.txt` includes full texts | https://github.com/basil00/WinDivert |
| cygwin1.dll | Red Hat and Cygwin contributors | LGPLv3 or later, with the Cygwin linking exception; `licenses/LGPL-3.0.txt`, `licenses/GPL-3.0.txt`, `licenses/Cygwin-linking-exception.txt` | https://cygwin.com/licensing.html |

## Sources for distributed native libraries

Matching sing-box 1.14.9, Xray-core 26.11.9, WinDivert 2.2.2 and Cygwin 3.4.10-1 source archives, including build files
and upstream notices, are supplied as `Zapret-Desktop-<version>-third-party-sources.zip`
on the same [release page](https://github.com/trankesh/zapret-youtube-discord-gui/releases)
as the EXE/ZIP. Their URLs, exact hashes, and binary comparisons are documented in
[licenses/SOURCES.md](licenses/SOURCES.md). The public source repository also
contains a verification/download script, `prepare-third-party-sources.ps1`.

The GUI launches winws2 as a separate process. WinDivert and Cygwin are dependencies of the engine.
Users may select an external compatible bundle, including one with native
components they have built themselves. The original Flowseal ZIP is embedded
without modification; its SHA-256 and binary inventory are in
`assets/bundle/NOTICE.md` (`UPSTREAM-NOTICE.md` in distribution).

## Design acknowledgement

**Feaqqu** co-designed the interface. The controls follow [Material Design 3](https://m3.material.io/) concepts.
The WPF implementation and hand-drawn icons are part of this project's own source.

## Domain presets

The original twelve service lists come from [NetZapret](https://github.com/RixyPow/netzapret/tree/65ebe2bca56b9aada6e0f0b88856e676dc319d29/config/lists).
The expanded catalog adapts selected entries from [NetZapret](https://github.com/RixyPow/netzapret/tree/6fc3421c2c5790decde53259371edef559279704/config/lists)
and [v2fly/domain-list-community](https://github.com/v2fly/domain-list-community/tree/51adeaf86cb21c3a32963d9f4a42e2e3d29f7f9c/data) with additional domains, categories and search aliases.
The license notices are included in [NetZapret-MIT.txt](licenses/NetZapret-MIT.txt)
and [domain-list-community-LICENSE.txt](licenses/domain-list-community-LICENSE.txt).

## External runtime and services

Windows, .NET Framework and the system curl are prerequisites, not redistributed
runtime components of this package. Microsoft and curl maintain their own terms.
Cloudflare, Google, Quad9, AdGuard and OpenDNS identify optional external DNS
services; no DNS-provider software or logo is bundled.

No affiliation with or endorsement by Flowseal, bol-van, Paratype,
WinDivert, Cygwin or the DNS providers is claimed.
