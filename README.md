# DocMe Eye Installer

Puts a procedural eye shader onto a VRChat avatar in four steps. Works with the DocMe eye shaders (sold separately) and with any other material meant for a flat eye.

## Install

1. Add the listing to VRChat Creator Companion: open **https://docmevr.github.io/vpm** and press **Add to VCC**, or add `https://docmevr.github.io/vpm/index.json` under Settings > Packages > Add Repository.
2. In your avatar project, press **Manage Project** and add **DocMe Eye Installer**.

Unity 2022.3 and VRChat SDK 3.5 or newer.

## Use

Open **Tools > DocMe > Eye Shader Installer**.

1. **Avatar**: drop your avatar in, or have it selected in the Hierarchy. The tool finds the eyes on its own.
2. **Eyes**: the found eyes are tinted in the Scene view (blue left, orange right). If a tint is wrong or missing, press *Fix* and click the iris.
3. **Look**: pick the eye material (*Eyes in this project* lists every DocMe eye you have), choose how to build the eye, set the size. The result shows on the avatar while you change settings. Press **Install eyes**.
4. **Done**: select leftover highlights and hide them in one go, fine tune size and position, show the original eyes for comparison, or remove everything again.

A warning that has a fix in the guide shows a **How to fix** button, which opens that fix on docme.dev in the window's language.

The live preview and *Show the original eyes* switch off by themselves before you save the scene, upload or press Play, so neither ends up in your avatar.

### Two ways to build the eye

- **Flat eye in the socket**: a new flat eye is placed behind the eyelids at the depth of the old iris, and the old eye is hidden. Works on every avatar.
- **Reuse the avatar's own eye**: the original eye surface gets the new shader, so it keeps moving with blinks and expressions. Best when the old eye is already a flat sheet; a round eye is flattened for you.

### Matching the avatar's iris

With **Match the avatar's iris** on, the new eye takes the size, shape and angle of the iris the avatar already has, so an oval iris stays oval while the pupil keeps its own shape. The size and position settings come on top of that. Eyes without a shape setting of their own take only the size, place and angle. The window tells you when that happens.

**Roundness** goes from the shape of the iris at 0 to a circle at 1, for an iris that looks stretched with the new eye in it.

Turn it off to get the round eye of older versions. Avatars you installed before keep the eyes they have.

### Building an eye socket (experimental)

Some avatars have their irises painted on eyeballs. A flat eye needs a hollow behind the lids there, so the window warns you and offers **Build an eye socket (experimental)**. Each eyeball then folds away, a white socket that hangs on the lids takes its place, and the new eye sits where the iris was painted. The lids still close over it, and it stays inside when the eyes look around.

The installer finds the edge of the lids by itself. If the white starts too far in or too far out, move **Lid edge** and watch the yellow line in the Scene view. **Auto** goes back to the edge it found.

Check blinks and expressions before you upload. Two things to know:

- Shapes that change the iris or pupil on the old eyeball no longer show, because the eyeball is gone.
- The skin behind the lids has to end in an open edge. If it is closed, the window says so and there is no socket.

### Moving the pupil

**Pupil toward nose** and **Pupil up** show for eyes whose shader can move its pupil. Both eyes move as a mirrored pair.

The matched shape and the moved pupil are saved in a material of the avatar's own, in `Assets/DocMe Generated/Materials`. The material you picked stays as it is, and whatever you change on it later still reaches the avatar.

### Eyes that react to blinking

Some eye materials can react to a blink. Pick one of them and the Look page shows **React when blinking**. The new eye then notices when the avatar shuts its eyes, whether that comes from VRChat's own blinking, face tracking or an expression. What it does then depends on the eye.

The avatar needs a blink: in the VRC Avatar Descriptor, *Eyelids* has to be set to *Blendshapes*, or to *Face Tracking* with shapes that shut the eyes. With *Flat eye in the socket* the new eyes become part of the face mesh, so moving or resizing them on the Done page needs **Apply changes**. The preview in the Scene view does not react.

### Hiding parts

Highlights or decorations from the old eye can sit on top of the new one. On the Done page press **Select parts to hide**, click them in the Scene view (they light up red; a second click unselects), then press **Hide selected parts** or Enter. Every hide rebuilds the mesh once, so select everything first. The hide tool is its own package, **DocMe Hide Mesh Islands**, which VCC installs together with this one; **Tools > DocMe > Hide Mesh Islands** works for any small part of a mesh.

Hidden parts are folded away by a blendshape and can be brought back at any time. If another blendshape pulls a folded part back into view, turn on *Delete hidden parts instead of folding them*.

## If the face disappears

The installer puts a generated copy of the face mesh on the avatar. If that copy goes missing (a copy of the avatar was reverted with an older version, or the file was deleted), the face shows nothing and face tracking has nothing to drive. The Done page then shows **Rebuild from the saved settings**, which puts the eyes and the hidden parts back from what the avatar remembers. An install made before the settings were recorded needs *Remove the eyes* and a fresh Install instead.

## Blendshapes on a reused eye

In *Reuse the avatar's own eye* mode the eye is drawn on the original iris vertices, so a widen or dilate blendshape that moves some of them stretches the drawn eye and bends its parallax. *Blendshapes and the eye* under Advanced on the Look page decides what happens: **As authored** keeps the shapes as they are, **Scale evenly** rewrites every shape so it moves and scales the whole eye as one flat sheet, and **Move only** rewrites them so the eye moves but never changes size. For pupil dilation use the shader's own pupil slider (it can be animated) rather than a mesh shape. The rewrite happens on Install; the Scene view preview shows the shapes as authored.

## Angled eyes

Under *Advanced* on the Look page, **Angle outward** turns each eye toward its own outer side and **Tilt up / down** tilts both. The right eye always mirrors the left. Use it on faces whose eyes sit on the sides, where a straight flat eye thins to a sliver when seen from the side. The parallax keeps working at any angle: the shader works in the eye surface's own tangent space, and the installer builds the tilted eye with its normals and tangents aligned to the tilted plane. The installer also stores a gaze bias in the mesh (UV3) that the DocMe eye shaders read, so an angled eye still looks straight ahead from the front instead of past the viewer; other eye shaders ignore it. **Roll** spins the eye around its view axis; it is mirrored on the right eye unless you turn the mirror off and give the right eye its own value.

### Blender round trip

The tool never changes your model file. It records what it did and rebuilds it when the FBX is reimported, so you can keep editing the model in Blender. Turn this off under Advanced on the Done page if you do not want that.

### Everything is reversible

**Remove the eyes** on the Done page restores the original mesh, and Ctrl+Z brings the eyes back. If **Apply changes** can't build the new eyes, the avatar keeps the eyes it had and the window says why.

Generated meshes live in `Assets/DocMe Generated/Meshes` (versions before 1.2 wrote them to `Assets/DocMe Generated/EyeInstaller`). A face copy with many blendshapes can be hundreds of MB. Files that Remove, Apply changes or an undo leave unused stay until Unity next starts, so Undo keeps working. Then the ones no scene, prefab or animation in the project uses are deleted. **Tools > DocMe > Delete Unused Generated Meshes** frees that space right away and asks first. It skips the files from the current session.

## Language

The window shows English or Japanese. It follows your PC's language until you pick one at the top of the window. With an NDMF tool installed (Modular Avatar, AvatarDoc) it shares that tool's language setting.

## License

MIT, for the installer only. The DocMe eye shaders are not included and may not be resold.
