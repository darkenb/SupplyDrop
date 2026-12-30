# Changelog

## 1.1.0

- The eight items added last show as small buttons under the item slot; one click selects the item again.
- Items that another mod has taken out of the game (GenesisBook's magnet, for example) are no longer offered.
- The window can be shown in English (default), Chinese or Turkish: the EN / 中文 / TR buttons under the title.

## 1.0.3

- Wrap Astral tabs in two rows and recover unlocked items missing from the picker grid.
- Hide picker tabs that hold no unlocked item (recipe-only tabs such as Catalysis and Recycling); the remaining tabs stay in one row when they fit, otherwise rows are balanced and centred.

## 1.0.2

- Clamp both the SupplyDrop window and the widened item picker inside the `rootCanvas` local rect (works properly on DSP's perspective `ScreenSpaceCamera` UI canvas; flips the picker right when left space is tight).
- Clear the selected item when switching saves (`GameMain.mainPlayer` change).
- Report the real `SetSandCount` delta (`after - before`) when the soil pile cap is reached.
- Confirm with `Enter` / `KeypadEnter` while the amount field is focused; use `VFInput.UseEscape()` when closing with `Esc`.
- Dirty-flag `ShowState()` to avoid per-frame string allocations; add null guards (`UIRoot.instance.uiGame`, `mainPlayer`, `package`, `history`, `itemPicker`), `OnDestroy()` cleanup, and assembly version metadata (`1.0.2.0`).

## 1.0.1

- Close button hover no longer sticks out of its frame: the box is 48 wide so the frame's slanted end stays clear of the button.

## 1.0.0

- First release: item slot with the game's own item picker (unlocked items only, modded items included), amount field with 1, 10, 100, 1,000 and stack presets, add to inventory.
