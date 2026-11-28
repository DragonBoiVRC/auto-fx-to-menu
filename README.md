<p align="center">
  <img src="Website/banner.png" alt="Auto FX To Menu" width="640">
</p>

<h1 align="center">Auto FX To Menu</h1>

<p align="center">
  Build your VRChat <b>Expression Parameters</b> and <b>Expressions Menus</b> straight from your FX controller.
</p>

<p align="center">
  <a href="https://github.com/DragonBoiVRC/auto-fx-to-menu/releases/latest"><img src="https://img.shields.io/github/v/release/DragonBoiVRC/auto-fx-to-menu" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/license-MIT-blue" alt="MIT license">
  <img src="https://img.shields.io/badge/VRChat-Avatars%20SDK%203-1f8ceb" alt="VRChat Avatars SDK 3">
</p>

Name your FX float parameters `Category/Item` and the tool turns each category into a submenu, so
you never hand-build menus again. It uses the plain VRChat Avatars SDK, with no Modular Avatar or
VRCFury needed.

## Features

- **Menus from your FX.** Every `Category/Item` float becomes a control. Every category becomes a submenu on your Main Menu.
- **Builds the blend trees too.** Point it at your animation clip folders and it creates the `Category/Item` parameters and 1D blend trees under your `Main` Direct tree.
  - **Toggles**: `<Category>/<Item>On.anim` + `<Item>Off.anim` pairs, as MACS makes them.
  - **Texture swaps**: `<Item> 1.anim`, `<Item> 2.anim`, ... become an **Int** with one button per texture.
  - **Hue shifts**: one clip that sweeps the hue becomes a **Float** radial slider.
- **Paged menus.** VRChat shows 8 controls per menu, so bigger menus split into **Page 2**, **Page 3** and so on.
- **Optional icons.** Photographs a 256x256 transparent icon for each toggle from its animation clip.
- **Review before you generate.** The scan lists everything it found. Fix a category, change a type or untick an item first.
- **Safe to re-run.** It never deletes from your FX controller, and it renames old parameters in place instead of duplicating them.

## Install (VCC)

Add the listing to the VRChat Creator Companion: **Settings > Packages > Add Repository**, then paste

```
https://dragonboivrc.github.io/auto-fx-to-menu/index.json
```

Then add **Auto FX To Menu** to your project from the Manage Project screen. The listing page is at
<https://dragonboivrc.github.io/auto-fx-to-menu/>.

## Quick start

1. Open **Tools > Auto FX To Menu**.
2. Drag in your **FX controller**, **Main Menu** and **Parameters** assets.
3. *(Optional)* Set the **Toggles**, **Texture Swaps** and **Hue Shifts** folders and click **Sync Clips To FX**.
   Otherwise click **Scan FX Layer**.
4. Review the list, then click **Generate Menus + Parameters**.

Back up your FX controller, Main Menu and Parameters assets first, since they are edited in place.
Menus are written to a `Generated/` folder next to your Main Menu.

## Types

| Type | Menu control | Used for |
|------|--------------|----------|
| **Bool** | Toggle | On/off clothing and props. The default. |
| **Int** | Submenu of buttons | Texture swaps. Values run 1..N. |
| **Float** | Radial puppet (slider) | Hue shifts. Names containing "Hue" are picked automatically. |

## Good to know

- **Parameter memory.** The window shows the bits the new parameters cost (Bool 1, Int and Float 8). VRChat's limit is 256 and the tool does not enforce it. A parameter compressor such as VRCFury's Parameter Compressor handles large setups at upload time.
- **Icons** are front-on and orthographic. Clips that only change materials or blendshapes produce no icon.
- **Hue shifts** are blended linearly between the sweep clip's first and last values.
- Compiled and used in Unity on VRChat SDK 3.x. Check the result in the menu before you upload.

More detail is in the [package README](Packages/com.opensource.autofxtomenu/README.md).

## Releasing

1. Bump `version` in `Packages/com.opensource.autofxtomenu/package.json`.
2. Run the **Build Release** workflow (Actions tab). It tags the version, makes the zip and
   `.unitypackage`, and publishes the GitHub release.
3. The **Build Repo Listing** workflow then rebuilds the listing site on GitHub Pages.

One-time setup: add a repository variable `PACKAGE_NAME` = `com.opensource.autofxtomenu`
(Settings > Secrets and variables > Actions > Variables), and set Pages to deploy from **GitHub Actions**.

## License

[MIT](Packages/com.opensource.autofxtomenu/LICENSE)
