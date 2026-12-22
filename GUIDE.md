# PipDesk: how to read the screen

## Focus

- **Two flashes, then one color:** something changed. All orange means a session needs you, all green means one finished.
- **A bright panel that keeps flashing:** a question is still open. It goes back to normal when you answer.
- **Orange row:** a session needs your input. It is always at the top.
- **Green row:** a turn finished. Review it. It clears when you start a new turn there, clear it from the tray, or after two hours.
- **Moving bars:** working. This includes tests or builds still running in the background after a Claude turn has ended.
- **Gold or coral:** a menu is open, or a session stopped or can't be read.
- **All clear:** nothing is working, waiting or freshly finished.

Rows are sorted with input first, then by newest change. When there are more than five, older finishes lose their row before working sessions do. Idle sessions are never shown.

To see the question alert, turn on **Sample data** and press **Test on USB**. Turn alerts off with **Device → Flash when a session needs you or finishes**.

**Device → Sound when a session needs you or finishes** plays one sound for a question and a different one for a finish. It is off until you turn it on.

## Six sessions

Choose a grid in **Scene → Six sessions**. Read the squares left to right, then top to bottom. An empty slot shows a dash.

- **Workshop** puts a tiny worker next to the provider.
- **Signal** puts the state first with the provider at the bottom.
- **Circuit** uses a different trace for each position. The meter shows status.

In **Scene → Tile colors**, choose **High contrast** for white working squares, black resting squares and orange requests, **Ivory** for the earlier cream palette, **Dark contrast** for a bright working strip on a dark square or **Original** for your earlier colors. The selection travels with a layout preset.

All three grids use an orange square for **Needs input**. The entire card pulses orange. One request cycles every four seconds. When several need input, the cards take turns. With motion off the cue stays bright orange. Requests for input come first, then the remaining sessions by latest activity. After 12 hours without a source timestamp update, a session disappears from both the panel and tray, unless it is waiting for your input. Check the written state for a menu, a stop or a completion. Long names wrap. Page marks mean more text follows in four seconds. **Animate tiles** switches off decorative motion without freezing state changes, title pages or the lock routine.

Turn on **Sample data**, and set **Sample sessions** to try different counts. Use **Extra-long sample names** to see how names fit. Turn **Sample data** off to return to the actual preview. Grid selection applies to the USB display even during a sample preview. Switching to another theme restores its previous row count.

## Other themes

Pick a theme under **Scene**:
- **Slavic Crew**: Tiny Crew pixel office — each session gets its own animated Slavic folklore monster at a workstation (Domovoi, Leshy, Vodyanoy, Zmaj, Kikimora, Vila, Bauk, Rusalka, Izbushka, Polevik).
- **Executive**: Clean, static professional dark-slate table with **zero animations**.
- **Minimal**: Airy, distraction-free dark canvas with subtle indicators.
- **Drava**, **Horizon**, **Fjord**, **Midnight**: Original landscape scenes kept intact.

## Names and privacy

An orange burst is Claude, a turquoise terminal Codex, a purple sparkle Gemini and a multicolored arch Antigravity. High contrast uses white icons.

**Device → Hide session names on the screen** shows short codes instead of names. **Hide names when inspecting** does the same in the PC view. While Windows is locked, names and tools are always hidden.

**Tray → Sessions** lists recent sessions including those off screen. Click a completed entry to clear just that turn. **Clear shown** applies to the preview. **Clear shown on USB** applies to the last frame sent. Extra rows rotate every eight seconds. A completion indicates a turn ended, without evaluating the result.

For another PC, copy PipDesk.exe. Only the optional portable layout travels with it. Keep previous settings files private.
