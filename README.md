# Monitor Audio

A Windows desktop app that controls the ASUS BE27ACSBK’s built-in speakers and boosts quiet playback by up to +12 dB. The volume controls require the ASUS monitor. Digital boost also requires the USB playback endpoint named **Speakers (Yeti Stereo Microphone)**.

## Download

[Download Monitor Audio for 64-bit Windows](https://github.com/ConnorBache/monitor-audio/releases/latest/download/Monitor-Audio-Windows-x64.zip), extract the ZIP, and open `Monitor Audio.exe`.

## Controls

- **Windows volume** adjusts the ASUS playback endpoint, including while another device is the default. **Mute** mutes the ASUS endpoint.
- **Monitor volume** adjusts the hardware volume in the ASUS Sound menu over DDC/CI. Click **Refresh** after changing it on the monitor itself. The on-screen menu also offers this setting under **Sound → Volume**.
- **Use monitor** makes the ASUS the normal Windows output. The current output is shown at the top of the app.
- **Start boost** sends ordinary Windows playback through the connected Yeti’s muted headphone output, adds up to **+12 dB** of digital gain, and plays the result on the ASUS. The app starts with +3 dB selected. Use the app’s volume and mute controls while boost is on. **Stop boost** or close the app to restore the previous Windows output. If the app exits unexpectedly, reopen it to restore the saved route.

Boost uses the Yeti’s playback endpoint and leaves the microphone input alone. Audio already playing to the Yeti, including calls configured to play there, will also come through the monitor during boost. Apps locked to another output must use the Windows default output to be boosted. The software route adds some delay and works with shared-mode Windows audio. Digital gain helps quiet sources reach the speakers’ existing output limit. The monitor has two 2 W speakers, so already-loud content has less headroom. [ASUS specifications](https://www.asus.com/displays-desktops/monitors/business/be27acsbk/techspec/)

## Build from source

Run `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1` on 64-bit Windows. The script uses the built-in .NET Framework compiler and writes `bin\Monitor Audio.exe`.
