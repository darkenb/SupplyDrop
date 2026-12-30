# SupplyDrop

A small cheat window in the game's own style that puts items straight into your inventory, like a sandbox tool that follows your progress.

In a game, `Ctrl+Shift+G` opens it; `Ctrl+Shift+G`, `Esc` or the window's X closes it. It is closed on the main menu and in the Esc menu. The EN / 中文 / TR buttons under the title set the language (English by default). The hotkey and the language are in `BepInEx/config/bug.dsp.supplydrop.cfg`.

1. Click the item slot. The game's own item picker opens with every item your research has unlocked so far, including items added by other mods. Locked items are not listed and cannot be added, and neither are items that another mod has taken out of the game.
2. Type an amount or use the presets: `1`, `10`, `100`, `1,000`, or `Stack` (one full stack of the chosen item).
3. Click **Add to inventory**.

The eight items you added last show as small icons under the slot: click one to choose it again. Items this save has not unlocked are left out.

Items go into the inventory only. If it is full, the window says how many fit; nothing is dropped on the ground. Soil pile is added to your soil count.

This is a cheat: it creates items from nothing. Use it on saves where you want that.

## Building from source

You need a current .NET SDK and the .NET Framework 4.7.2 targeting pack. The game, Unity and BepInEx assemblies are referenced from your own installation and are not part of this repository.

```text
dotnet build -c Release "-p:DSPGamePath=D:\Games\Dyson Sphere Program" "-p:BepInExCorePath=C:\path\to\BepInEx\core"
```

The output is `bin/Release/net472/SupplyDrop.dll`. Copy it to `BepInEx/plugins/SupplyDrop/`.

## License

MIT, see [LICENSE](LICENSE).
