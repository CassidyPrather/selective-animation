# Wirenook Selective Animation

Things a VRChat avatar does for only some of the people looking at it:
whoever its wearer points at and marks, or whoever carries the same
circle.

Package: `net.wirenook.selective-animation`. Needs the VRChat Avatars SDK
3.10.6 or newer, [Modular Avatar](https://modular-avatar.nadena.dev/) and
[`net.wirenook.assets`](https://github.com/CassidyPrather/wirenook-assets).

It descends from [VRLabs' Selective Animation](https://github.com/VRLabs/Selective-Animation),
which found the trick this is built on, and it shares no code with it.
Where theirs needs Final IK (two raycast rigs, a contact pair and three
constraints, and so no Quest), this needs one `VRCRaycast`.

**None of it has run in VRChat yet.** The editor checks everything an
editor can (see [What has and has not been checked](#what-has-and-has-not-been-checked)),
and the package carries a [probe](#the-probe) for the rest: wear it with a
friend watching and five lamps say which parts work.

## What is in it

| Prefab | What it does | Synced bits | What counts for rank |
| --- | --- | --- | --- |
| `Wirenook Selective Animation` | Aim with your head, see a reticle, hold a button to mark whoever it is on, hold another to unmark, clear everyone. | 4 | 2 raycasts, 1 constraint; on PC 160 triangles and 4 bones for the reticle, joined to the avatar's mesh |
| `Wirenook Selective Pointer` | The least there is: selected means pointed at, right now. What VRLabs' prefab does. | 1 | 1 raycast, 1 constraint |
| `Wirenook Circle` | Membership of the circle named "Wirenook": true for viewers who carry it too. | 0 | 2 constraints, 1 contact |
| `Wirenook Selective Probe` | The first and a circle, with seven lamps over your head that show what each viewer's client worked out, and one experiment. | 7 | 2 raycasts, 3 constraints, 1 contact; 400 triangles, and on Android and iOS a material slot |

Drag one onto an avatar; Modular Avatar wires up the menu, parameters and
animator at build time. On their own the first three do nothing you can
see: they give your animator parameters to build on.

| Parameter | Kind | True on the client of |
| --- | --- | --- |
| `SelectiveAnimation/Selected` | float, 0 or 1 | each viewer who is selected |
| `SelectiveAnimation/IsSelected` | bool | the same; VRLabs' name, so an animator written for their prefab reads this one |
| `SelectiveAnimation/Pointed` | float, 0 or 1 | the viewer the pointer is on now |
| `SelectiveAnimation/Level` | float, 0 to 1 | how far a viewer is towards being marked |
| `Circle/<name>/Seen` | bool | each viewer who carries the circle |

Declare the one you want in your own FX controller with the same name and
kind and use it in transitions. It is never true on your own client: you
cannot point at yourself, and a circle does not count its own wearer. Add
`IsLocal` where you want yourself included.

### In code

Everything is generated, and the generators are the API
(`Wirenook.SelectiveAnimation.Editor`):

```csharp
Circle.Prepare();                                       // once, before editing prefabs
FeaturePrefab.Edit(prefabPath, root =>
{
    var selector = Selector.Configure(root, new SelectorOptions(), meshPath);
    var staff = Circle.Configure(root, "Staff");

    var fx = ControllerBuilder.Rebuild(controllerPath);
    selector.AddLayers(fx);

    // Who it is for: the circle and me, or anyone I selected while the mode is 4.
    var visible = staff.Members.Or(Audience.WhenEqual("My/Mode", 4).And(selector.Selected));
    visible.Layer(fx, "My Visible", shownClip, hiddenClip);
    fx.Save();

    FeaturePrefab.Merge(root, fx.Controller);
    FeaturePrefab.Parameters(root, selector.Parameters().Concat(staff.Parameters()).ToArray());
    selector.AddMenu(menuFolder);
});
```

- **`Audience`** is who something is for, as each viewer's client can
  tell: `selector.Selected`, `selector.Pointed`, `circle.Peers` (the other
  members), `circle.Members` (them and the wearer), `Audience.Wearer`,
  `Audience.Others`, `Audience.Friends`, and any parameter of your own
  (`WhenTrue`, `WhenAbove`, `WhenEqual`). They combine with `Or`, `And`
  and `Not`. `audience.Layer(fx, name, forThem, forTheRest)` adds a layer
  that plays one motion on the clients of the audience and the other on
  everyone else's; `transition.For(audience)` puts the same condition on
  a transition of your own.
- **`SelectorOptions`**: where the pointer leaves from (`Aim`: the head,
  or either hand), how far it reaches, whether there is a latch, whether
  there is a second ray (`Sight`: the reticle, and the check that nothing
  is in the way), whether fists are buttons, the timings, `Paint` (what
  the reticle is drawn with, and on which platforms), and `AimParameter`
  to aim while a synced bool of your own feature is on, in place of the
  selector's switch.
- **`SelectorNames`** and **`CircleNames`** hold every parameter and tag
  name. A second selector on one avatar takes another prefix.

## How pointing works

VRChat keeps the body of the person whose client it is on a layer of its
own, `PlayerLocal`. Everyone else's is on `Player`. So on any one client
there is exactly one collider on `PlayerLocal`: the viewer's own.

A `VRCRaycast` on the avatar is run by every client that shows the
avatar, each from the pose it sees. The selector casts one along the
pointer against `PlayerLocal` alone, and its result goes into a parameter
that is not synced. On the client of the person pointed at, it hits. On
every other client, the wearer's included, there is nothing on that layer
in its path. That is the whole mechanism; the rest is making it hard to
get wrong.

**A second ray** is cast from the same place against the world and the
`Player` layer. It does two jobs with one component:

- On the wearer's client it is the reticle: it ends on the first wall or
  person in the way, and the marker lies there.
- On a viewer's client, where that viewer's own body is not on its
  layers, it is whatever else the pointer meets first. If that is nearer
  than the viewer, the viewer is not being pointed at; a wall or another
  person is. Without this the pointer goes through walls and through
  everyone standing in a line. A quarter of a metre of slack lets the
  chair someone sits in, or the table they lean on, not count.

**The rays leave from a mount that follows the head** by a constraint,
not from an object under the head: VRChat shrinks the wearer's own head
out of their view, and everything under it goes with it. The head's gaze
is the default because it is steady over the network and the same on a
desktop as in a headset; a hand is an option.

**The reticle** is a white ring where the pointer lands, lying on the
surface, the same size in view at any distance. On a person it gains
four cyan brackets (a local-only contact at the reticle looks for the
colliders VRChat gives every humanoid). Only the wearer sees it.

The reticle wears the shared `wirenook` material, which on PC is one any
wirenook prop has already brought. On Android and iOS it can be a
material slot the avatar's rank has no room for, so the prefab leaves
the reticle out of those builds, and someone wearing one aims without
it. An avatar that can spare four texels of its own material keeps the
reticle everywhere and pays nothing for it: `SelectorOptions.Paint`
takes the material and where on it white, cyan, green and orange are.

## How marking works

With the latch, pointing selects nobody by itself. The wearer holds
**mark** (a synced bit) while the reticle is on someone:

- **On that viewer's client** a level fills while the pointer is on them
  and the bit is up, and they are selected when it is full: 0.3 seconds.
  If the pointer slips off, the level drains at half that pace and does
  not start again from nothing, so a ray that flickers at the edge of
  someone still gets there. A pointer sweeping across a room with the
  button held marks nobody on the way.
- **On the wearer's client** the brackets close in while the button is
  held on someone, and a green disc pops into the ring after 0.55
  seconds without a break. Their client cannot know what anyone else's
  decided; the disc means "held for long enough that it must have". The
  extra quarter second is how far apart the pointer's pose and the bit
  may arrive at the viewer and still overlap for the whole 0.3.

**Unmark** is the same act the other way, with an orange disc. **Clear
all** unmarks everyone at once: the wearer's client holds that bit up
for three quarters of a second however short the tap, so it reaches
everybody.

Several people can be selected; each is marked in turn. Being selected
lasts until they are unmarked or everything is cleared, whether or not
the wearer goes on aiming.

**Controls.** In the menu: Aim, Mark (hold), Unmark (hold), Clear all,
and "Fists as buttons". With that last one on (it is saved, and is the
wearer's own setting), a right fist is Mark and a left fist is Unmark
while aiming; a hand that is already a fist when aiming starts has to
open first. While aiming, both hands are claimed
(`WirenookHandClaim`), so an avatar that reads those shows no facial
expression for a fist, with the setting on or off.

**What is lost, and when.** Who is selected is held nowhere but in each
viewer's own copy of the avatar's animator.

- A viewer whose copy of the avatar is loaded again (they hid and showed
  it, the wearer changed and changed back, they left and returned) is no
  longer selected. The wearer is not told.
- Someone who joins later was never selected, which is correct, and
  cannot be told who is.
- The wearer has no list. The reticle's disc is the only receipt.
- Changing avatar clears everyone.

## How a circle works

Each member of a circle carries two contacts with the circle's tag, both
held at the world's origin:

- a **beacon**: a sender that is *local only*, so it exists on its
  wearer's own client and nowhere else;
- a **watch**: a receiver whose parameter is not synced, so every client
  works it out for itself.

On a member's client, their own beacon is there, and it touches the
watch on every other member's avatar: `Circle/<name>/Seen` comes true on
those copies. On the client of someone outside the circle there is no
beacon at all, because every member's is on that member's client only,
so nothing comes true. That is how a set of avatars can be seen by each
other and by nobody else: show the body `For(circle.Members)`.

A contact reaches three metres at most. Both contacts are therefore
moved to the world's origin by a constraint whose source is a prefab
that is never placed in a scene (such a source resolves to the origin;
VRLabs' World Constraint established this), so every member's beacon and
watch are in one place however far apart the members are.

An avatar can be in several circles. A circle that nothing in the
avatar's animators reads is removed by Avatar Optimizer, receiver and
all.

A circle is a courtesy, not a lock. The tag is in the uploaded avatar
for anyone who cares to read it, and an avatar built with that tag is a
member. VRChat fixed a bug in 2025 where local-only contacts were
dropped from an avatar when someone else in the room had worn the same
one; if a circle stops working when two members wear the same avatar,
that is where to look.

## The probe

`Wirenook Selective Probe` is the package's test rig, for the questions
only a VRChat client can answer. Put it on an avatar a friend can also
wear, and upload it. Seven balls stand over your head, dark until lit,
and each is lit separately on each viewer's client. From the wearer's
left to their right:

| Lamp | Lit for | If your friend sees it |
| --- | --- | --- |
| white | everyone, by a synced bit | Animations play and the probe is out. If this one is dark, they have your avatar's animations switched off; nothing else means anything. |
| cyan | whoever the pointer is on | The ray against `PlayerLocal` runs on a viewer's client and hits only them: the premise of the package. Check a third person does *not* see it. |
| green | whoever is selected | The latch holds. Mark them, look away: it stays. Clear: it goes. |
| magenta | whoever is wearing a probe too | A local-only sender and an unsynced receiver meet at the world's origin, at any distance. Dark for a friend in any other avatar. |
| orange | wherever a parameter driver ran | Drivers run on a remote copy of an avatar for a parameter that is not synced. |
| warm yellow | everyone, while you have "Synced lamp" on | A synced bool you set from the menu arrives on other clients, by itself. |
| lavender | everyone but you | `IsLocal` is false on other clients' copies of you and true on yours. |

You see your own white, orange and warm yellow and never your own cyan,
green, magenta or lavender: that is by design, not a failure.

**The experiment, "Strand me".** While it is on, every renderer of your
avatar is switched off on everyone else's client, lamps and all, the way
the first invisible switch of `net.wirenook.adventure-tools` hid people.
It answers one question: does VRChat go on running the animator of
somebody else's avatar when nothing of it is drawn? Switch it on, have
your friend look straight at where you stand, switch it off. If you come
back for them, it does. If you stay gone (until they hide and show your
avatar, or you change into it again), it does not, and anything that
hides an avatar has to leave a renderer on to come back: which is how
the invisible switch now works. A build's checks leave this layer
alone, by its name (`Experiment: `).

Two minutes, with one friend:

1. Menu > Selective Probe > Aim. A white ring follows your gaze. Is it
   there, does it lie on walls, does it gain brackets on your friend?
2. Look at your friend. They should see cyan while you do, and not when
   you look away or when something is between you.
3. Hold Mark (or a right fist) on them until a green disc pops into the
   ring. They should now see green, and go on seeing it. Hold Unmark (a
   left fist) for an orange disc, or Clear all: green goes.
4. Have them wear the same avatar. Both of you should see magenta on
   the other, across the room and across the world.
5. Ask whether they see orange, and lavender.
6. Switch on "Synced lamp": they should see warm yellow come on.
7. Strand me, on and off, while they look at you (above).

If cyan fails, nothing with a pointer works and the package is back to
contacts and Final IK. If magenta fails, circles need another way to
find the local viewer. If only orange fails, only `IsSelected` (the
bool) is affected: use `Selected` (the float), which no driver touches.

## What has and has not been checked

Checked in the editor (`Tools > Wirenook > Selective Animation > Verify`):

- **The latch against a model of itself.** `LatchModel` is the same four
  states and thresholds in plain code, with tests of its own (a held
  pointer selects, a sweep and a tap do not, a flickering pointer does,
  unmarking mirrors marking, clearing empties, and the wearer's
  confirmation implies the viewer was selected for any delay between
  pose and bit up to the margin). The check plays the generated animator
  with the values a client would give it, twelve courses of events, and
  holds each frame's answer to the model's. They agree to within three
  frames.
- **Who the rays are cast for**: neither while not aiming, both on a
  viewer's client, only the second on the wearer's.
- **Something in the way** stops a mark, and something within the slack
  does not.
- **The reticle's states** on the wearer's client, a break in the hold
  starting the count again, and that nobody else's client shows any of
  it.
- **The probe's lamps** for each combination a client could hold.
- **The wiring**: each ray's layers, version and reach; that the SDK's
  own "Hit Worlds" mask is the one used here (read from the SDK's code:
  Default, Environment, and layers 22 to 31); which contacts are local
  only; that the mount is not under a bone; the number of synced bits.
- **A build**: on an avatar of 62,000 triangles the selector added 160
  triangles, 4 bones, 1 constraint and 4 synced bits and left its rank
  where it was (Good), with its shapes joined to the avatar's mesh.
  Built as Android's would be, the selector left a Medium avatar Medium,
  its reticle not being in that build; the probe, whose lamps are, took
  it to Poor by the one material slot.

Not checked, because only a client can:

- **That a raycast against `PlayerLocal` hits on the pointed-at viewer's
  client and nowhere else.** The documentation implies it (custom layers
  are allowed, and that layer is the local player's); nobody is known to
  have published it. The cyan lamp.
- **That a local-only sender on one avatar touches an unsynced receiver
  on another**, and that contacts held at the world's origin are
  evaluated however far the avatar is from it. The magenta lamp.
- **How steady the pointer is on someone else's client.** The ray leaves
  from the head as that client sees it, a moment late and smoothed. The
  latch's forgiveness is a guess at how much that matters.
- **Whether someone seated in a station still has their collider**, and
  what a world's own trigger colliders do to the second ray.
- **Whether a ray's result is in place before the animator reads it** in
  the same frame. If not, everything is a frame later than drawn here.
- **How the fists read as buttons** on each kind of controller. The
  menu has every control for the ones where they do not.

## Rebuilding the generated assets

`Tools > Wirenook > Selective Animation > Rebuild`
(`Wirenook.SelectiveAnimation.Editor.SelectiveAnimationBuild.Rebuild`).
The reticle and the lamps are meshes made in code (`SkinnedShapes`);
there is no model to export.

## Development

Requires Unity 2022.3.22f1 (see `ProjectSettings/ProjectVersion.txt`) via a VPM
client (prefer [ALCOM](https://vrc-get.anatawa12.com/en/alcom/)), and the
[.NET SDK](https://dotnet.microsoft.com/download) 11 for the headless checks.

The Unity project at the repository root is the development harness. It
takes `net.wirenook.assets` from a checkout of
[wirenook-assets](https://github.com/CassidyPrather/wirenook-assets) beside
this one (`../wirenook-assets`). The simplest way to get that layout is to
work in [cass-avatar](https://github.com/CassidyPrather/cass-avatar), which
mounts this repository and its siblings as submodules under `modules/`.

```bash
scripts/check-meta.sh          # every visible file has a committed .meta
scripts/check-manifests.py     # package.json sanity across Packages/
scripts/format.sh --check      # dotnet-format over the CI-visible C#
scripts/test.sh                # headless NUnit run of Runtime/Core + Tests
scripts/build-packages.sh      # VPM .zip + .unitypackage per package -> dist/
```

Pre-commit hook and git filters: `scripts/setup-git.sh`

Release: bump `version` in the package's `package.json`, commit and push,
then push a tag named for that version (`v` and the number). CI makes the GitHub release and attaches the `.zip`
and `.unitypackage`; the listing at
[CassidyPrather/vpm](https://github.com/CassidyPrather/vpm) picks them up
once this repository is in its `githubRepos`.

## Legal

Copyright 2026 Cassidy Prather <cassidy@wirenook.net>

Everything in this repository henceforth is licensed under
[AGPLv3](https://www.gnu.org/licenses/agpl-3.0.html) (See `LICENSE`) unless
otherwise specified.

As a special exception, the copyright holders give permission to link this
Program with the VRChat SDK and with Unity Technologies' proprietary engine
components, and to convey the resulting work under terms of your choice,
provided that you also convey the Corresponding Source of this Program under
the terms of the GNU Affero General Public License version 3 in all other
respects. (This exception also in `LICENSE_ADDENDUM`.)

## Credits

Descended from https://github.com/vrchat-community/template-package
([VRCHAT DISTRO LICENSE FILE](https://github.com/vrchat-community/template-package/blob/d9cf13fe9f56867cbf7315a4dbbf1901bc1537ec/Packages/com.vrchat.core.bootstrap/License.md))

The idea of pointing at one viewer by their own `PlayerLocal` collider is
[VRLabs' Selective Animation](https://github.com/VRLabs/Selective-Animation)
(hfcRed, jellejurre, Wakam; MIT), and the world-origin constraint source is
VRLabs' World Constraint. No code or asset of theirs is in this repository.

Third-party material is inventoried in [CREDITS.md](CREDITS.md).
