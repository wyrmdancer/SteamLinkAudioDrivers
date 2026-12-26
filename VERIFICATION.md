# Steam Link Audio Drivers verification guide

**Both virtual cables passed the tone tests on Windows Server 2022 x64, build 20348, after matching the audio formats.** With the original settings, a 997 Hz tone came through the microphone at about 459 Hz. Muting Steam Streaming Speakers silenced the AUX recording endpoint.

## Prepare and verify the files

Download and extract the [tested repository revision](https://github.com/wyrmdancer/SteamLinkAudioDrivers/archive/9a9e42e862ec0662b13ff0ef8784b6d22ac501d4.zip). If you received the tools separately, extract them into the repository root alongside the Steam VAC folder. Open Windows PowerShell 5.1 in that directory using the same architecture as Windows.

Run the first command to check file hashes and catalog signatures. The second command also checks each INF and SYS against its catalog. It requires the Windows SDK's SignTool on PATH and uses the Authenticode policy (/pa). Windows applies its kernel driver policy during installation and loading.

```powershell
powershell.exe -NoProfile -File .\Verify.ps1
powershell.exe -NoProfile -File .\Verify.ps1 -SignTool signtool.exe
```

## Find the INF files and install the drivers

Show file name extensions in File Explorer. Choose the folder matching your Windows version and architecture. [Issue #4](https://github.com/wyrmdancer/SteamLinkAudioDrivers/issues/4)

| Windows | 64-bit | 32-bit |
| --- | --- | --- |
| Windows 10 | Steam VAC/drivers/Windows10/x64 | Steam VAC/drivers/Windows10/x86 |
| Windows 8.1 | Steam VAC/drivers/Windows8.1/x64 | Steam VAC/drivers/Windows8.1/x86 |

Keep the package files together. Right-click **SteamStreamingMicrophone.inf** and **SteamStreamingSpeakers.inf** individually and select **Install**. Alternatively, we installed the Windows 10 x64 packages on Server 2022 by running these commands in an elevated PowerShell window from the repository root.

```powershell
Push-Location '.\Steam VAC\drivers\Windows10\x64'
pnputil /add-driver *.inf /install
Pop-Location
```

Restart if prompted. Check both devices in Device Manager. If installation fails, look for the corresponding ROOT device ID in `%windir%\inf\setupapi.dev.log`. To remove the devices, uninstall both Steam Streaming devices in Device Manager and restart if prompted.

## Configure the cables and troubleshoot a missing microphone

Open **mmsys.cpl**. On both the Recording and Playback tabs, right-click an empty area and select **Show Disabled Devices**. Enable the microphone and, for the second cable, Internal AUX Jack. Under **Properties → Advanced**, set all four endpoints to **16-bit, 48,000 Hz, stereo**. Choose two channels explicitly for recording devices. Check **Configure → Stereo** for both playback devices. Reopen each properties window to confirm the settings. [Issue #5](https://github.com/wyrmdancer/SteamLinkAudioDrivers/issues/5)

| Select in the playback app | Select in the recording app |
| --- | --- |
| Speakers (Steam Streaming Microphone) | Microphone (Steam Streaming Microphone) |
| Speakers (Steam Streaming Speakers) | Internal AUX Jack (Steam Streaming Speakers) |

If the microphone is missing, check Windows Audio and Windows Audio Endpoint Builder, device status, and pending restarts. If it appears but capture fails with 0x80070005, check **Privacy → Microphone → Allow desktop apps to access your microphone** and reopen the app. The VM initially denied access. We temporarily enabled capture for the tests and restored the original permission afterward.

## Run the checks

Close audio applications and disable monitoring through physical speakers or headphones. Start with both virtual outputs unmuted. The script compiles C# using NAudio 1.10.0 from NuGet and verifies the package's SHA-256 hash. For offline use, save the [NAudio package](https://api.nuget.org/v3-flatcontainer/naudio/1.10.0/naudio.1.10.0.nupkg) to `%TEMP%\naudio.1.10.0.nupkg`. The tests process audio in memory.

```powershell
powershell.exe -NoProfile -File .\Audio.ps1
powershell.exe -NoProfile -File .\Audio.ps1 -Signal
powershell.exe -NoProfile -File .\Audio.ps1 -Signal -Aux -MuteTest
```

- **No arguments** checks services, Plug and Play devices, installed SYS hashes, and active endpoints. The checks expect the original adapter names. A different driver version installed by Steam may fail the hash comparison.
- **-Signal** plays tones at 1% amplitude on each output and measures the microphone cable and Speakers WASAPI loopback.
- **-Aux** measures the second cable through its recording endpoint.
- **-MuteTest** requires active AUX. It sets Steam Streaming Speakers to 10%, measures the signal before, during, and after mute, and checks silence at the source. Let it finish so it can restore the initial volume. If the volume jumps or audio still passes through, pause or mute the sending app. [Issue #2](https://github.com/wyrmdancer/SteamLinkAudioDrivers/issues/2)

Exit code zero means the requested checks passed. SKIP identifies omitted checks. An exception or nonzero exit code indicates failure.

The test analyzes at least half a second of first-channel samples per tone. The expected frequency must have an amplitude above 0.00001 and more than ten times the reference amplitude. Silence allows a peak of one 16-bit quantization step and requires tone amplitude below 0.000001.

## VM results

| Check | Result |
| --- | --- |
| Windows 8.1 and 10 packages, x86 and x64 | All 28 hashes matched the reference revision. Eight catalog signatures were valid. SignTool verified all 16 INF/SYS members. An altered INF copy failed verification as expected. |
| Windows 10 x64 drivers on Server 2022 | Microphone 8.33.15.17 and Speakers 17.56.13.764 were running with PnP error code 0. Windows requested a restart. Testing took place before restarting. |
| Original microphone settings | Playback used 48 kHz stereo and capture used 44.1 kHz mono. The 997 and 1531 Hz tones arrived at approximately 459 and 702 Hz. |
| Matching formats in shared mode | Both tones passed through the microphone, WASAPI loopback, and AUX. AUX was initially disabled. |
| Speakers mute | Volume stayed at 10%. AUX peak was zero during mute. Audio resumed after unmuting. We could not reproduce the jump to maximum volume reported in #2. |

These results cover local virtual audio in one VM. Native Windows 8.1 and 10, x86 runtime behavior, persistence across restarts, Steam Remote Play with a remote client, channel separation, and long-term stability remain untested. The repository contains Valve's compiled drivers without their source code. The changes cover diagnostics and configuration.
