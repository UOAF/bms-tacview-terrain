# Falcon BMS 4.38 terrain for Tacview

A single Windows installer for oakdesign’s Falcon BMS 4.38 terrain pack. It adds 437 color adaptive SkyVector chart tiles, high-resolution terrain for Korea, Hellas, Balkans, and Israel, and the Korea Tactical Range (KOTAR) static-object overlay.

## Install

1. Install [Tacview 1.9.5 or newer](https://www.tacview.net/download/latest/) and use its **64-bit** executable. The author recommends **32 GB of RAM** for all four heightmaps. The installer needs **11 GiB** free on the destination drive.
2. Close Tacview and download the x64 EXE from [Releases](https://github.com/UOAF/bms-tacview-terrain/releases/latest).
3. Run the EXE, review the destination, and type **Y** to install. The default destination is **%ProgramData%\Tacview**. The EXE contains the full terrain pack and runs offline on x64 Windows 10 or 11. If Windows reports access denied for the destination, run the installer as administrator.
4. Open a Falcon BMS 4.38 replay in Tacview. Select **Options → Terrain → Falcon BMS**, then open **Terrain Display Mode**, select **3D**, and enable **Custom textures**.

The installer is unsigned. To compare its SHA-256 against the release’s checksum file, run this in PowerShell from the download folder.

~~~powershell
Get-FileHash -Algorithm SHA256 .\BMS-Tacview-Terrain-1.0.0-x64.exe
~~~

## Build from source

Clone this repository on x64 Windows 10 or 11. The build uses PowerShell, Windows curl, and the C# compiler included with .NET Framework 4.x. Run this from the repository root.

~~~powershell
.\Build.ps1
~~~

The script downloads the pinned inputs from the author’s [BMS Tacview collection](https://drive.google.com/drive/folders/1NZfydQtnW96oSA7bdPicBsC11d1YoOit), verifies their sizes and SHA-256 hashes against [assets.json](assets.json), and writes the EXE and SHA-256 checksum file to **dist**. If Google Drive’s direct download is unavailable, download the seven files named in the manifest into **assets** and rerun the build. To use a different cache, pass **-AssetDirectory**.

Verify an EXE’s embedded payload with **--verify**. To test an installation in a disposable directory, use **--quiet --target "C:\path\to\test-data"** with the parent folder where setup should create **Data**.

## Backups and rollback

Each install that makes changes writes an **installed-files.txt** receipt under **%ProgramData%\Tacview\Backups\BMS-Terrain-\***. The same folder holds replaced files under their original paths relative to the Tacview data root. The installer also backs up earlier chart variants at coordinates covered by this pack.

To roll back, close Tacview and open the backup folder for that installation. Move the files listed in **installed-files.txt** out of the Tacview data root. Then copy the backup’s **Data** folder back into the Tacview data root if that backup contains one.

## Credits and license

Terrain, chart tiles, and KOTAR overlay by **oakdesign**. See the [original Falcon BMS forum post](https://forum.falcon-bms.com/topic/32175/tacview-skyvector-map-tiles-and-high-res-heightmaps-for-4.38) and the [author’s installation guide](https://docs.google.com/document/d/1vBCDSW_cuuycMV4EWz8N060lWTicDHBsWR3q5w5d9jM/edit).

The [MIT license](LICENSE) covers the installer source. The terrain assets retain their original terms. This pack is for flight simulation.
