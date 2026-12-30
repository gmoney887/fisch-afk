# Fat Dad's Fisch AFK Pro

A Windows fishing assistant for Roblox Fisch, built with C#, WPF and OpenCvSharp. It observes the game window and sends mouse/keyboard input; it does not read or modify game memory.

## Download and start

Download the Windows x64 ZIP from [GitHub Releases](https://github.com/gmoney887/fisch-afk/releases). Preview releases are for testing; read their validation limits.

1. On Windows 10/11 x64, extract the entire ZIP into a new folder.
2. Run `FischMacroCS.exe`. The portable package includes the .NET runtime; no SDK installation is needed.
3. Open Fisch in Roblox, move to a fishing spot, and put the rod in slot **1**, or select its slot in **My fishing setup**.
4. Keep **AFK Performance** and **Save clips** enabled for the first trial. Enable **Live camera** to watch the preview instead; this turns off AFK Performance.
5. Click **Check readiness**, then **Start Fishing**. Keep Roblox visible and watch the first few catches.

Controls:

- **F6 / Start–Stop button:** start fishing, or queue a stop after the current cast/bite/reel cycle. Press again to stop immediately. A timed-out cycle stops without recasting.
- **End:** emergency stop.
- **F7:** re-equip the selected rod.

To reroll an item, equip it and open the Appraiser’s **Can you appraise it again?** dialogue. In the app, choose **Loot → Appraise…**, enter the item and desired mutation, and start. Each roll spends the fee shown in Fisch. The app checks the equipped item after each roll, including rolls that leave it plain. Set a maximum number of rolls or use **0** to continue until the target appears. F6 or End stops the run. Appraisal uses Windows’ English text recognition.

For harpoon fishing, click **Harpoon Assist** under **Game View**, then aim and fire yourself. The app minimizes and clicks the **PULL!** and **CURSE!** circles for you. F6 or End stops it, and so does switching away from Roblox or resizing its window. It never casts, reels or changes your fishing stats.

Each PC keeps its own settings and local recordings under `%LOCALAPPDATA%\FischAFKPro`. Recordings may contain player names and chat; review them before sharing. The download does not include developer settings or recordings.

## Current behavior

- Predictive cast release, visual shake clicks with mouse movement, and bar/fish tracking.
- Random Rod is recognized automatically. Its black fish marker is tracked on both the white and dark red control bar. You can also select **Random Rod (Black / white)** under **Minigame Theme**.
- Santa's Wishkeeper is recognized automatically. Its red and blue control bar is tracked under the snow, gift and rope decorations. You can also select **Santa's Wishkeeper (Red / blue)** under **Minigame Theme**.
- The Oppressor is recognized automatically. Its bar and blade marker are tracked on the guitar neck, and its spiked ball is parried with a right click, which must be the special action button in Fisch's settings. You can also select **Oppressor (Guitar neck)** under **Minigame Theme**.
- Halibut Harpoon is recognized automatically. While its blue **!** is up, the control bar is held over both the mark and the fish. You can also select **Halibut Harpoon (Indigo / gold)** under **Minigame Theme**. **Harpoon Assist** also clicks the blue **PULL!** circles of its harpoon gun form.
- Noiseform is recognized automatically. The shape that flashes over the middle of the screen is read, and the control bar is held on the zone with that shape when the zones appear, which comes before the fish. You can also select **Noiseform (Green)** under **Minigame Theme**.
- Nate's Blade is also recognized with the Never After skin, which has a dark plum bar and a white fish. You can also select **Nate's Blade: Never After skin** under **Minigame Theme**.
- Fabulous Rod and Lemonade Serenade are recognized automatically. You can also select **Fabulous Rod (Pink / cyan)** or **Lemonade Serenade (Yellow / white)** under **Minigame Theme**.
- Fallen Divinity is recognized automatically in its angel and devil forms. You can also select **Fallen Divinity (White / gold or black)** under **Minigame Theme**.
- Fairylight Line is recognized automatically by its string of lights, and stays tracked while a bulb lights up its marker and meter. You can also select **Fairylight Line (Blue / string lights)** under **Minigame Theme**.
- Pinion's Aria is recognized automatically. The falling music notes are followed, and the control bar goes to each one, keeping the fish inside when both fit. You can also select **Pinion's Aria (Cyan / violet)** under **Minigame Theme**.
- Start remains requested through supported interruptions, with guarded input and paced recovery retries.
- Confirmed catches and Unknown outcomes are tracked separately; companion rewards do not count as the player's catch.
- AFK Performance reduces preview and interface overhead while retaining stored preferences.
- Bounded local recordings and replay support diagnosis of missed detections and stopped sessions.

## Preview limitations

Recent live trials reported 129 confirmed catches, one Unknown and no failures across about 32 minutes. These are application counters, with selected transitions independently inspected; the Unknown still needs review. This is not a completed two-hour soak or a guarantee of unattended operation on another PC.

End-to-end reconnect, idle-only heartbeat acceptance, physical hotkeys and broader PC/display configurations still need live validation. Position holding/return after drift or respawn is not implemented. Aquarium claiming is best effort: unconfirmed claims close the panel and defer, while interrupted closes retry during recovery so AFK fishing can resume. Reviewed visual templates and replay tests cover these paths. A September 26 live claim awarded 115,380 C$ and 15,752 XP. A subsequent live check verified the corrected panel closure; failure recovery while fishing remains replay-tested, not live-verified. Crate opening now includes reviewed recognition assets and regression tests: it selects a crate stack, replaces the quantity with a high upper bound (999999) for Roblox to clamp to the available amount, checks for visible quantity text and that the inventory changed, and repeats up to the configured stack-batch limit. Zero means until verified empty, capped at 999 batches per command. Batch opening is implemented and regression-tested; live batch validation is pending. After a run, a summary read with Windows' text recognition lists the crates opened and items obtained; items it could not read are reported as missing or uncertain. A September 26 live app trial confirmed ten consecutive crate openings with new reward notifications; empty-inventory completion and other display configurations remain unverified. Manual loot actions minimize the macro to prevent its pinned window from intercepting game clicks.

## Development

Continuing development in a new session? Read the [AFK handoff and prioritized remaining work](docs/AFK-HANDOFF.md) first. It distinguishes the published preview, local changes, verified test snapshots and unfinished live acceptance.

Requires the .NET 10 SDK on Windows:

```powershell
dotnet build FischMacroCS.slnx -c Release
dotnet test FischMacroCS.slnx -c Release
./scripts/Test-WithCoverage.ps1
```

For a local self-contained build:

```powershell
dotnet publish FischMacroCS.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish-local
```

Required regression fixtures are included. Tests depending on optional private images explicitly skip when those images are unavailable. See [the regression matrix](docs/AFK-REGRESSION-MATRIX.md) and [feature acceptance ledger](docs/FEATURE-ACCEPTANCE.md) for evidence and open checks.
