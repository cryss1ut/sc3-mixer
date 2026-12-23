# Button lighting

[User guide](guide.md) · [Русский](lighting.ru.md)

Open **Lighting** in the top navigation. Drafts survive navigation, changes to channel and button assignments, and language changes within the same profile. A profile switch asks before discarding unsaved changes. Clicking the preview selects buttons, including 48V. It never switches phantom power or runs a button action.

## Pause the on-screen colors

Clear **Animate lights** at the bottom of **Deck** to hold the colors of the 12 on-screen buttons. Muting still shows the assigned mute color. Unmuting restores the paused color. The meters, the **Lighting** editor and the physical SC3 stay live.

The switch applies to every profile and is included in settings exports. After a restart or a change of lighting scheme, the app takes a new still frame. To resume, check **Animate lights** or use **Settings → General**.

## Keep the current lighting

**Built-in** leaves the SC3 in its current mode on startup. If your device runs the rainbow wave, it keeps running. On K7 and earlier extensions from K3 onward, you can choose one of the eleven built-in modes or Off and save. This changes the device-wide mode by stepping through the available modes and checking each reply. A physical key press or missing reply can stop the sequence early. The preview approximates the effect and does not track the phase of the LEDs.

## Edit individual buttons

1. Choose **Zones**. Pick a button from the list or on the deck, select **Sides**, **Bottom**, **A–D** or **All**, or use Ctrl + click to change the selection. Sides includes A–D.
2. Choose an effect or a preset for just that selection. Set brightness and, for timed effects, speed. Use the picker, HEX or RGB. The editor only shows controls that affect the selection. Rainbow wave and Spectrum generate their own colors. Solid, Breathing and Pulse use one color each. For two-color effects, choose A or B before editing.
3. Choose **Mute** to preview a color without muting sound. Only keys assigned to mute are affected. In an automatic color mode, click **Mute color** again to close its picker. A button bound to channel or master mute uses this color when Windows reports that target muted. Native white status lights take priority on the device.
4. Save the profile. Switching to Built-in retains the last saved scheme for later. Save and Cancel affect only the open section. An unfinished color cannot be applied, even after reconnecting.

Audio visualizer uses the existing Windows peak meters. The bottom row follows the corresponding channel. Side buttons follow the loudest unmuted channel. No audio is recorded. Presets never assign apps or button actions.

**Fader position** blends the colors at 0% and 100% using the physical travel of a selected fader, even during silence. Choose a fader for a single key or a group. **Auto** pairs the four bottom buttons and A–D with the four faders in physical order. The upper side buttons use the nearest outer fader. Fixed jack gains and Windows volume do not affect this effect.

## Top meters

K5, K6 and K7 show the SC3's actual LEDs. By default the left bank covers MIC and LINE IN, the right bank HEADPHONE and LINE OUT. The mixer reads the display along with the controls. It targets 64 ms between reads at rest and 40 ms during fader or button activity. Brief peaks can fall between reads. The bars remain dark on previous firmware. Windows app activity stays visible below each channel.

In **Lighting → Top meters**, select a layout and click **Save meters**. Button light drafts are kept separate, including any pending built-in mode change. The right panel shows the channel peaks and, when volume scaling is enabled, the maximum number of LEDs at the current Windows volume. You can also click a meter LED on the deck. Example cards show three input and eight output segments. The deck always shows the actual device feedback. The green, amber and red positions are fixed.

K6 and K7 support eight layouts. **Default** and **Swap sides** show both signals. **Mirror input** or **Mirror output** repeats one signal symmetrically. **Higher peak** shows the larger of the two bars on both sides. **Input only** and **Output only** darken the opposite half. **Off** darkens both. This setting is independent of button RGB and does not change gain, mute or audio routing. The default layout returns when the mixer exits or loses its connection and the control lease expires. The startup animation is unchanged.

### Output signal on K7

Under the deck in **Lighting → Top meters**, choose **Output signal**. **SC3 output · default** keeps the built-in output indicator. **Highest channel peak** follows the longest active channel bar. Pick one channel by name to follow it alone. Click **Save meters** to keep this choice in the profile. A full quit or connection loss returns control to the device.

Each app's fader sets how high its signal can reach. Lowering it shortens the bar even during a steady note. Silence and a fader at zero both give a dark bar. If several apps share a channel, the mixer scales each peak by its own app volume before taking the maximum. With **Highest channel peak**, another playing channel can take over as you turn the first one down. Select a single channel to watch that fader alone.

The default layout keeps the input on the left. The output follows the selected signal on the right, with 11 software segments rounded to 9 physical ones. A channel at 10 of 11 lights 8 of 9 LEDs. Brief differences can occur during USB and screen updates. Muted or missing channels contribute zero. This shows Windows session activity and does not change gain. It cannot measure listening loudness. **Mirror output** repeats the selected signal on both halves.

To make the output LEDs respond to the keyboard volume wheel, enable **Follow Windows volume** for a channel or **Highest channel peak**. Set **Full scale at** to the Windows volume that should allow a strong peak to light all nine LEDs. For example, with a 40% reference, a full peak lights up to five LEDs at 20% and nine at 40% or higher. Above the reference the bar keeps following the music. Muting the default Windows output or turning it down to zero clears the output signal.

This option uses the default Windows playback volume even if an app plays through another device. It affects only the upper meter. The channel bars, jack levels and actual volume stay unchanged. Save the setting per profile. Clear the checkbox to follow the app faders alone. A dedicated master fader always follows the default output volume, which is counted only once.

## Hardware status

The [Windows patcher](k7.md) builds **K7** from the original V22 package. K7 supports all 12 RGB zones, meter layouts and the Windows output signal. Earlier versions still work with the mixer. K3 previews custom colors on screen. From K4 onward, the device can display them. The app displays **K4** for both K4 and K4.1.

On the first K4 build, CUSTOM B stays white in Zones because the mute indicator routine reads the zone flag as an extra LED. **K4.1** limits that routine to the four bottom buttons. A short test on one SC3 confirmed the colors of all 12 buttons, unchanged jack levels during the test and a return to the built-in rainbow wave. Long-term stability during USB playback remains unverified.

K4 through K7 use a 36-byte RGB frame in place of a normal status poll. Two matching reports are required before sending. If acknowledgments stop, the host falls back to native lighting. Save the Zones section again to make one new attempt. Pressing the device RGB key suspends the custom effect. Save Zones again to resume. Quitting the mixer stops renewing the display lease.

**K5 was tested offline. K6 was tested on one SC3.** A short test confirmed the K6 USB report, the right-hand meter, mirrored output during fader movement and return to the default layout. During playback the on-screen meters matched the device and keyboard mute worked. All eight layouts passed offline tests. K5 adds two 9-bit LED masks to the existing status reply. The preview mirrors whatever the SC3 displays, including temporary indications while moving a fader. The fader position effect itself works with K4.1.

**K7 was tested on one SC3.** USB feedback confirmed all ten output lengths from zero to nine LEDs and the return to the built-in signal when host control stopped. A change generally appeared in the next report. The jack levels stayed constant during this test. With Spotify playing alone and **Highest channel peak** selected, the deck and the on-screen output meter followed the music channel. Both went dark on pause.

Run `python diagnostics/check_deck_k4.py`, `python diagnostics/check_deck_k5.py`, `python diagnostics/check_deck_k6.py` or `python diagnostics/check_deck_k7.py` for standalone checks. With a verified local base and tools, `--with-v22` tests the complete image in memory. Neither command accesses hardware.

## If sound stops responding

**Check USB** displays the default Windows output and counts gaps of three seconds or more between updates since launch. Sleep, disconnects and UI stalls can all cause gaps. The displayed master level is reported by Windows. It cannot confirm what you hear. If the device ignores master mute, pause playback in the app before troubleshooting.
