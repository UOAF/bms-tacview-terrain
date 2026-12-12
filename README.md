# Falcon BMS 4.38 terrain for Tacview

A single offline Windows installer for oakdesign’s Falcon BMS 4.38 terrain pack. Choose a SkyVector chart style, any combination of the four high-resolution heightmaps, and the Korea Tactical Range (KOTAR) overlay.

## Install

1. Install [Tacview 1.9.5 or newer](https://www.tacview.net/download/latest/) and use its **64-bit** executable. The author recommends **32 GB of RAM** for all four heightmaps. Allow around **10 GiB** free on the destination drive for the full pack.
2. Close Tacview and download the x64 EXE from [Releases](https://github.com/UOAF/bms-tacview-terrain/releases/latest).
3. Double-click the EXE to open the setup window. It detects Falcon BMS 4.38 from the Windows registry or common installation folders and preselects Korea and any supported add-on theaters it finds. Use **Browse** to pick a different BMS folder. With no BMS folder detected, Korea is the suggested heightmap and all choices are available.
4. Choose one chart style or **Skip charts**, check the heightmaps and KOTAR overlay you want, and click **Install**. The default destination is **%ProgramData%\Tacview**. The EXE runs offline on x64 Windows 10 or 11. If Windows reports access denied for the destination, run the installer as administrator.
5. Open a Falcon BMS 4.38 replay in Tacview. Select **Options → Terrain → Falcon BMS**, then open **Terrain Display Mode**, select **3D**, and enable **Custom textures**.

The BMS folder is used to suggest heightmaps. Installation writes to the Tacview data folder.

The installer is unsigned. To compare its SHA-256 against the release’s checksum file, run this in PowerShell from the download folder.

~~~powershell
Get-FileHash -Algorithm SHA256 .\BMS-Tacview-Terrain-1.1.0-x64.exe
~~~

## Headless install

Command-line options run without a setup window or prompts. As in v1.0.0, **--quiet** installs the full pack by default. **--headless** is equivalent.

~~~powershell
# Install the full pack to the default Tacview data folder.
.\BMS-Tacview-Terrain-1.1.0-x64.exe --headless

# Install full charts and Korea/Balkans heightmaps, with the overlay skipped.
.\BMS-Tacview-Terrain-1.1.0-x64.exe --headless --chart-style full --heightmaps KTO,BTO --no-kotar

# See the detected paths and component selection before installing.
.\BMS-Tacview-Terrain-1.1.0-x64.exe --dry-run --heightmaps auto
~~~

| Option | Values and behavior |
| --- | --- |
| **--chart-style** | **adaptive** (default), **adaptive-bw**, **full**, **transparent**, or **none** |
| **--heightmaps** | **all** (default), **auto** (detected theaters), **none**, or a comma-separated list of **KTO** (Korea), **HTO** (Hellas), **BTO** (Balkans), and **ITO** (Israel) |
| **--kotar** / **--no-kotar** | Include (default) or skip the KOTAR overlay |
| **--bms-dir** | Override the detected Falcon BMS installation directory |
| **--target** | Override the Tacview data root. Supply the parent of **Data**, for example an isolated test folder. |
| **--dry-run** | Print the selected paths and components without installing |
| **--verify** | Verify the embedded asset checksums |
| **--help** | Show command-line usage |

When a component is skipped, any existing copy is kept. Choosing a new chart style replaces earlier variants for the same coordinates. The installer backs them up and preserves heightmap definitions for unselected theaters.

## Build from source

Clone this repository on x64 Windows 10 or 11. The build uses PowerShell, Windows curl, and the C# compiler included with .NET Framework 4.x. Run this from the repository root.

~~~powershell
.\Build.ps1
~~~

The script downloads the pinned inputs from the author’s [BMS Tacview collection](https://drive.google.com/drive/folders/1NZfydQtnW96oSA7bdPicBsC11d1YoOit), verifies their sizes and SHA-256 hashes against [assets.json](assets.json), and writes the EXE and SHA-256 checksum file to **dist**. If Google Drive’s direct download is unavailable, download the seven files named in the manifest into **assets** and rerun the build. To use a different cache, pass **-AssetDirectory**.

The four upstream chart sets contain the same 437 JPEGs byte for byte. Tacview reads the chart mode from their filenames. The EXE bundles one copy and applies the suffix from the selected upstream style.

## Backups and rollback

A completed install that makes changes writes an **installed-files.txt** receipt under **%ProgramData%\Tacview\Backups\BMS-Terrain-\***. The same folder holds replaced files under their original paths relative to the Tacview data root. For a custom target the backup is under that folder instead.

To roll back, close Tacview and open the backup folder for that installation. Move the files listed in **installed-files.txt** out of the Tacview data root. Then copy the backup’s **Data** folder back into the Tacview data root if that backup contains one.

## Credits and license

Terrain, chart tiles, and KOTAR overlay by **oakdesign**. See the [original Falcon BMS forum post](https://forum.falcon-bms.com/topic/32175/tacview-skyvector-map-tiles-and-high-res-heightmaps-for-4.38) and the [author’s installation guide](https://docs.google.com/document/d/1vBCDSW_cuuycMV4EWz8N060lWTicDHBsWR3q5w5d9jM/edit).

The [MIT license](LICENSE) covers the installer source. The terrain assets retain their original terms. This pack is for flight simulation.
