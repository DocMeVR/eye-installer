# DocMe Eye Installer

Puts an eye shader onto your VRChat avatar in four steps. You don't need Blender, and your model file stays as it is.

It works with the [DocMe eyes](https://docme.booth.pm) (sold separately) and with any other material made for a flat eye.

[日本語](Docs~/README.ja.md)

<p>
<img src="https://raw.githubusercontent.com/DocMeVR/eye-installer/main/Docs~/images/en-eyes.png" alt="Page 2 of the installer, which found both eyes on the avatar." width="32%" align="top">
<img src="https://raw.githubusercontent.com/DocMeVR/eye-installer/main/Docs~/images/en-look.png" alt="Page 3 with the eye material, two ways to build the eye and the sliders." width="32%" align="top">
<img src="https://raw.githubusercontent.com/DocMeVR/eye-installer/main/Docs~/images/en-done.png" alt="Page 4 after the install, with buttons to hide leftovers and sliders to fine-tune." width="32%" align="top">
</p>

## How it works

1. The installer looks for the avatar's eye bones and the part of the mesh that hangs on each one.
2. It saves a copy of the face mesh in `Assets/DocMe Generated` and puts that copy on the avatar.
3. On the copy, each iris is laid flat and gets the eye material. It is still part of the face, so it moves with blinks and expressions. The depth you see is painted by the eye shader.
4. Old highlights that lie on top of the iris are folded into the head.

That is the default, **Reuse the avatar's own eye**. The second way is under [Options](#options).

All of this happens in Unity. You upload the mesh copy, the new eyes and their material, and the installer stays behind.

## What you need

- Unity 2022.3 and VRChat SDK 3.5 or newer
- A humanoid avatar with both eye bones set
- An eye material

## Install

1. Open **https://docmevr.github.io/vpm** and press **Add to VCC**.
2. In the Creator Companion, press **Manage Project** on your avatar project and add **DocMe Eye Installer**. DocMe Hide Mesh Islands comes with it.

If the button does nothing, add `https://docmevr.github.io/vpm/index.json` under **Settings > Packages > Add Repository**.

## Use

Open **Tools > DocMe > Eye Shader Installer**. The [install guide](https://docme.dev/guides/eye-installer/install/) has a picture for every step.

1. **Avatar.** Drag your avatar in from the Hierarchy.
2. **Eyes.** In the Scene view, the left eye turns blue and the right one orange. If a color is in the wrong place or missing, press **Fix left eye** or **Fix right eye** and click the iris.
3. **Look.** Pick your eye material and set the size. The avatar shows the result while you change things. Then press **Install eyes**.
4. **Done.** Old highlights still on top? Press **Select parts to hide**, click them and press **Hide selected parts**. You can also fine-tune the size and position here.

Upload the avatar as usual. The preview turns itself off before you save, upload or press Play.

## Options

You find these on the Look page. Some only show up when your avatar or your eye material can use them.

| Option | What it does |
|---|---|
| **Reuse the avatar's own eye** | The old eye gets the new shader, so it still moves with blinks and expressions. |
| **Flat eye in the socket** | A new flat eye behind the eyelids, the old one hidden. For avatars whose own eye is cut off at the edge or can't be found. |
| **Match the avatar's iris** | The new eye takes the size, shape and angle of the old iris. **Roundness** brings it back toward a circle. If the iris is painted in a hollow of the eyeball, the eyeball stays, only the paint is covered, and expressions still move the eye. |
| **Build an eye socket (experimental)** | For irises painted on a round eyeball, where a flat eye can't sit. Each eyeball is swapped for a white socket behind the lids, and **Lid edge** sets where the white starts. Expressions that changed the old eyeball no longer show, so try yours before you upload. |
| **Pupil toward nose**, **Pupil up** | Moves both pupils, if the eye shader can do that. |
| **React when blinking** | Tells the eye when the avatar shuts its eyes. What happens then is up to the eye. The avatar needs *Eyelids* set in its VRC Avatar Descriptor. |
| **Angle outward** (Advanced) | Turns the eyes outward, so they don't look thin from the side on a narrow face. |
| **Blendshapes and the eye** (Advanced) | Keeps a reused eye from stretching when an expression plays. |

## Good to know

- **Your model changed?** The avatar remembers its settings, and the eyes are built again when Unity imports the new file.
- **Want the old eyes back?** On the last page, open **Advanced** and press **Remove the eyes**.
- **Keep the folder `Assets/DocMe Generated`.** Your avatar wears the meshes in there. If one goes missing, the face disappears. The last page then shows **Rebuild from the saved settings**.
- **Need the space?** A mesh copy can be hundreds of MB. Unused ones are deleted the next time Unity starts, or right away with **Tools > DocMe > Delete Unused Generated Meshes**.
- **Your eye material isn't edited.** The avatar gets its own copy, saved next to the first material of its head. If the head has none, the copy goes into a folder `EyeShader` next to the model. Change the colors on the copy. You find it on page 3 under **This avatar's copy**.
- **Eyes that show through the hair** still do. If the old eye had stencil settings and the new eye's shader has them too, the copy takes them over.

## Help

- [Something looks wrong](https://docme.dev/guides/eye-installer/problems/)
- [Update the installer or an eye](https://docme.dev/guides/eye-installer/update/)
- [Report a bug](https://github.com/DocMeVR/eye-installer/issues)

Many warnings in the window have a **How to fix** button that opens the right spot in the guides. The window speaks English and Japanese. You switch at the top.

## License

MIT, for the installer only. You may use it, change it and build on it, also in something you sell. Keep the copyright notice with it, that is the credit to DocMe (https://github.com/DocMeVR). The DocMe eyes are not included and may not be resold.
