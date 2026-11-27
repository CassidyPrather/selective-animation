using System;
using System.Collections.Generic;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDKBase;
using Wirenook.Assets;
using Wirenook.Assets.Editor;
using Wirenook.SelectiveAnimation.Core;

namespace Wirenook.SelectiveAnimation.Editor
{
    /// <summary>Where the pointer leaves the avatar from.</summary>
    public enum AimFrom
    {
        /// <summary>The way the head faces. Steady over the network, and the same on a desktop as in a headset.</summary>
        Head,
        RightHand,
        LeftHand,
    }

    public sealed class SelectorOptions
    {
        /// <summary>Prefix of every parameter; a second selector on one avatar needs its own.</summary>
        public string Prefix = SelectorNames.DefaultPrefix;

        public AimFrom Aim = AimFrom.Head;

        /// <summary>Metres the pointer reaches.</summary>
        public float Reach = 30f;

        /// <summary>
        /// Mark, unmark and clear. Without it there is no memory: a viewer
        /// is selected exactly while the pointer is on them, which is what
        /// VRLabs' Selective Animation does.
        /// </summary>
        public bool Latch = true;

        /// <summary>
        /// A second ray, against the world and other people. It gives the
        /// wearer a reticle, and it lets a viewer's client tell that
        /// something stands between: without it the pointer goes through
        /// walls and through everyone in a line.
        /// </summary>
        public bool Sight = true;

        /// <summary>
        /// Metres something may be in front of a viewer and still not count
        /// as in the way: the chair they sit in, the table they lean on.
        /// Two people closer together than this along the ray are both
        /// pointed at.
        /// </summary>
        public float Slack = 0.25f;

        /// <summary>Fists as buttons while aiming: the right marks, the left unmarks.</summary>
        public bool Gestures = true;

        /// <summary>
        /// A synced bool of the feature this selector is part of, to aim
        /// while it is on in place of the selector's own switch (which then
        /// is neither declared nor on the menu).
        /// </summary>
        public string AimParameter;

        public LatchTiming Timing = new LatchTiming();

        /// <summary>
        /// What the reticle is drawn with. As it stands: the shared wirenook
        /// material, on PC only, because on Android and iOS that material
        /// can be a slot the avatar's rank has no room for. Someone wearing
        /// such a build aims without a reticle. An avatar that gives the
        /// reticle a few texels of its own material keeps it everywhere.
        /// </summary>
        public ShapePaint Paint = new ShapePaint { PcOnly = true };

        /// <summary>
        /// Where the eyes are from the head bone, in metres, with the avatar
        /// standing at rest: up and forward. It need not be exact; the
        /// reticle shows where the ray really lands.
        /// </summary>
        public Vector3 HeadOffset = new Vector3(0f, 0.08f, 0.1f);
    }

    /// <summary>
    /// Picks out the people an avatar's wearer points at, on those people's
    /// own clients.
    ///
    /// VRChat keeps the local viewer's body on a layer of its own,
    /// <c>PlayerLocal</c>, which exists on that viewer's client and nowhere
    /// else. A ray cast along the pointer against that layer alone, with
    /// its result in a parameter that is not synced, therefore hits on
    /// exactly one client: the one of whoever is being pointed at. That is
    /// the whole trick, and it is one <c>VRCRaycast</c> where VRLabs'
    /// Selective Animation (which found the trick) needed two Final IK
    /// raycasts, a contact pair and three constraints.
    ///
    ///   Eye or Hand   moved onto the head or a hand by Modular Avatar
    ///   Mount         follows it by a constraint; the rays leave from here
    ///   Mount/Me      the ray against PlayerLocal
    ///   Mount/Sight   a ray against the world and other people
    ///   Reticle       where Sight ends; the wearer's marker lies there
    ///   Reticle/Touch a local-only receiver: is a body at the reticle?
    ///
    /// The mount is not under the head, because VRChat shrinks the wearer's
    /// own head out of their view and everything under it goes with it.
    ///
    /// The second ray does two jobs with one component. On the wearer's
    /// client it is the reticle. On a viewer's client, where the viewer's
    /// own body is not on its layers, it is whatever else the pointer meets
    /// first; if that is nearer than the viewer, the viewer is not being
    /// pointed at, a wall or another person is.
    ///
    /// Layers, on every client: which rays are cast (Aim), how much nearer
    /// the viewer is than anything else (Sense), whether the pointer is on
    /// them (Pointed), and, with the latch, the pace their level moves at
    /// (Drive) and the level itself (Latch). On the wearer's client: the
    /// reticle and its confirmation, the fists as buttons, and the clear
    /// pulse.
    ///
    /// Nothing that decides who is selected uses a parameter driver; the
    /// answer is a float an animation writes (<see cref="SelectorNames.Selected"/>).
    /// <see cref="SelectorNames.IsSelected"/> is the same answer copied
    /// into a bool by a driver, which VRChat documents as running on
    /// remote copies of an avatar too.
    ///
    /// None of this has run in VRChat.
    /// </summary>
    public sealed class Selector
    {
        /// <summary>VRChat's layer for every player but the one whose client this is.</summary>
        public const int PlayerLayer = 9;

        /// <summary>VRChat's layer for the player whose client this is.</summary>
        public const int PlayerLocalLayer = 10;

        /// <summary>
        /// What a raycast set to "Hit Worlds" collides with, by VRChat's
        /// documentation: Default, Environment and the layers left to world
        /// authors (22 to 31). SDK 3.10.6 builds the same mask for itself
        /// when the component wakes.
        /// </summary>
        public const int WorldLayers = (1 << 0) | (1 << 11) | unchecked((int)0xFFC00000);

        /// <summary>Radius of the reticle's ring, in metres, at arm's length and nearer.</summary>
        private const float ReticleSmallest = 0.012f;

        /// <summary>Metres its radius grows for each metre away, which keeps it the same size in view.</summary>
        private const float ReticlePerMetre = 0.012f;

        /// <summary>How near the reticle a body has to be for the wearer to be told it is on someone.</summary>
        private const float TouchRadius = 0.45f;

        /// <summary>Seconds the clear bit stays up, whatever the tap that asked for it: long enough to reach everyone.</summary>
        public const float ClearSeconds = 0.75f;

        private const string IsLocal = "IsLocal";

        private readonly GameObject _root;
        private Transform _me;
        private Transform _sight;
        private Transform _size;
        private Transform _ring;
        private Transform _lock;
        private Transform _marked;
        private Transform _unmarked;

        public SelectorOptions Options { get; }
        public SelectorNames Names { get; }

        /// <summary>The synced bool the rays are cast while: the selector's own, or the one it was given.</summary>
        public string Aim => string.IsNullOrEmpty(Options.AimParameter) ? Names.Aim : Options.AimParameter;

        /// <summary>Whoever the pointer is on right now.</summary>
        public Audience Pointed => Audience.WhenAbove(Names.Pointed);

        /// <summary>Whoever is selected: marked and not since unmarked or, without the latch, pointed at.</summary>
        public Audience Selected => Audience.WhenAbove(Names.Selected);

        private Selector(GameObject root, SelectorOptions options)
        {
            _root = root;
            Options = options;
            Names = new SelectorNames(options.Prefix);
        }

        /// <param name="meshPath">Where the reticle's mesh is stored, for a selector with <see cref="SelectorOptions.Sight"/>.</param>
        public static Selector Configure(GameObject root, SelectorOptions options, string meshPath)
        {
            if (options.Reach <= 0f || options.Reach > 1000f) throw new ArgumentOutOfRangeException(nameof(options), "A raycast reaches at most 1000 m.");
            if (options.Slack < 0f || options.Slack >= options.Reach) throw new ArgumentOutOfRangeException(nameof(options), "The slack has to be less than the reach.");
            var selector = new Selector(root, options);
            selector.Build(meshPath);
            return selector;
        }

        private void Build(string meshPath)
        {
            var holder = FeaturePrefab.Child(_root, "Selector");

            Transform origin;
            if (Options.Aim == AimFrom.Head)
            {
                Remove(holder, "Hand");
                var eye = FeaturePrefab.Child(holder, "Eye");
                FeaturePrefab.AttachToBone(eye, HumanBodyBones.Head);
                // Keeps facing the way the avatar faces, whichever way the head bone's own axes point.
                eye.GetComponent<ModularAvatarBoneProxy>().attachmentMode = BoneProxyAttachmentMode.AsChildKeepRotation;
                var offset = FeaturePrefab.Child(eye, "Offset");
                offset.transform.localPosition = Options.HeadOffset;
                origin = offset.transform;
            }
            else
            {
                Remove(holder, "Eye");
                var bone = Options.Aim == AimFrom.LeftHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                var hand = FeaturePrefab.Child(holder, "Hand");
                FeaturePrefab.AttachToBone(hand, bone);
                // Fitted to the avatar's own fingers like any held tool, so the ray leaves along them.
                var grip = FeaturePrefab.Ensure<WirenookHandGrip>(FeaturePrefab.Child(hand, "Grip"));
                grip.hand = bone;
                grip.alongFingers = 0.1f;
                grip.intoPalm = 0f;
                grip.held.Clear();
                origin = grip.transform;
            }

            var mount = FeaturePrefab.Child(holder, "Mount");
            var follow = FeaturePrefab.Ensure<VRCParentConstraint>(mount);
            follow.ClearSources();
            follow.AddSource(new VRCConstraintSource
            {
                SourceTransform = origin, Weight = 1f, ParentPositionOffset = Vector3.zero, ParentRotationOffset = Vector3.zero,
            });
            follow.IsActive = true;
            // Unlocked constraints re-measure their offset instead of moving the object.
            follow.Locked = true;
            follow.FreezeToWorld = false;
            follow.RebakeOffsetsWhenUnfrozen = false;

            var me = FeaturePrefab.Child(mount, "Me");
            _me = me.transform;
            Ray(me, Names.Me, 1 << PlayerLocalLayer, FeaturePrefab.Child(me, "End").transform, align: false);

            if (!Options.Sight)
            {
                Remove(mount, "Sight");
                Remove(holder, "Reticle");
                Remove(holder, "Shapes");
            }
            else
            {
                var reticle = FeaturePrefab.Child(holder, "Reticle");
                reticle.transform.localPosition = new Vector3(0f, 1.5f, 2f);
                var sight = FeaturePrefab.Child(mount, "Sight");
                _sight = sight.transform;
                // Not PlayerLocal: on the wearer's client that is the wearer, and on a viewer's it is
                // the one body this ray is there to look past.
                Ray(sight, Names.Sight, WorldLayers | (1 << PlayerLayer), reticle.transform, align: true);

                var touch = FeaturePrefab.Ensure<VRCContactReceiver>(FeaturePrefab.Child(reticle, "Touch"));
                touch.shapeType = ContactBase.ShapeType.Sphere;
                touch.radius = TouchRadius;
                // The wearer's own question, asked on their client only; free for rank.
                touch.localOnly = true;
                touch.allowSelf = false;
                touch.allowOthers = true;
                // The colliders VRChat gives every humanoid avatar.
                touch.collisionTags = new List<string> { "Head", "Torso", "Hand", "Foot", "Finger" };
                touch.receiverType = ContactReceiver.ReceiverType.Constant;
                touch.parameter = Names.OnPerson;

                // Lifted off the surface it lies on, towards whoever is looking.
                var size = FeaturePrefab.Child(reticle, "Size");
                size.transform.localPosition = new Vector3(0f, 0f, 0.02f);
                _size = size.transform;
                _ring = FeaturePrefab.Child(size, "Ring").transform;
                _lock = FeaturePrefab.Child(size, "Lock").transform;
                _marked = FeaturePrefab.Child(size, "Marked").transform;
                _unmarked = FeaturePrefab.Child(size, "Unmarked").transform;
                foreach (var bone in new[] { _size, _ring, _lock, _marked, _unmarked }) bone.localScale = Vector3.one;

                // Few faces: the wearer alone sees these, and every avatar pays for them.
                var shapes = new SkinnedShapes(Options.Paint).Arc(_ring, "glow-white", 0.8f, 1f, segments: 16);
                for (var corner = 0; corner < 4; corner++)
                    shapes.Arc(_lock, "glow-cyan", 1.3f, 1.6f, 20f + 90f * corner, 50f, 3);
                shapes.Arc(_marked, "glow-green", 0f, 0.6f, segments: 12)
                    .Arc(_unmarked, "glow-orange", 0f, 0.6f, segments: 12)
                    .Build(holder, "Shapes", meshPath);
            }

            if (Options.Gestures)
            {
                Claim(FeaturePrefab.Child(holder, "Right Hand Claim"), WirenookHand.Right);
                Claim(FeaturePrefab.Child(holder, "Left Hand Claim"), WirenookHand.Left);
            }
            else
            {
                Remove(holder, "Right Hand Claim");
                Remove(holder, "Left Hand Claim");
            }
        }

        private static void Remove(GameObject parent, string name)
        {
            var stale = parent.transform.Find(name);
            if (stale != null) UnityEngine.Object.DestroyImmediate(stale.gameObject);
        }

        private void Ray(GameObject holder, string parameter, int layers, Transform result, bool align)
        {
            var raycast = FeaturePrefab.Ensure<VRCRaycast>(holder);
            var serialized = new SerializedObject(raycast);
            // Version 1.1 is the one that can hit other players.
            serialized.FindProperty("version").enumValueIndex = (int)VRCRaycast.RaycastComponentVersion.Version_1_1;
            serialized.FindProperty("raycastDirection").vector3Value = Vector3.forward;
            serialized.FindProperty("distance").floatValue = Options.Reach;
            serialized.FindProperty("collisionMode").enumValueIndex = (int)VRCRaycast.CollisionMode.HitCustomLayers;
            serialized.FindProperty("customCollisionLayers").intValue = layers;
            serialized.FindProperty("resultTransform").objectReferenceValue = result;
            // The reticle lies on what it lands on, its forward axis out of the surface.
            serialized.FindProperty("applyRotation").boolValue = align;
            serialized.FindProperty("alignmentAxis").vector3Value = Vector3.forward;
            // A miss reads as the far end: ratio 1, which is what Sense expects of "nothing there".
            serialized.FindProperty("behaviorOnMiss").enumValueIndex = (int)VRCRaycast.MissBehavior.SnapToEnd;
            serialized.FindProperty("parameter").stringValue = parameter;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            // Cast only while aiming (the Aim layer).
            raycast.enabled = false;
        }

        private void Claim(GameObject holder, WirenookHand hand)
        {
            var claim = FeaturePrefab.Ensure<WirenookHandClaim>(holder);
            claim.hand = hand;
            // Synced, so the same for everyone: no expression for a fist that is a button.
            claim.parameter = Aim;
        }

        /// <summary>Adds the selector's layers to a controller that is merged from the feature's root.</summary>
        /// <param name="title">What the layers are called, before their own names.</param>
        public void AddLayers(ControllerBuilder fx, string title = "Selective")
        {
            var names = Names;
            var prefix = names.Prefix;
            fx.Bool(Aim).Bool(IsLocal).Bool(names.MeHit).Float(names.MeRatio)
                .Float(names.Pointed).Float(names.Selected).Bool(names.IsSelected).Float(names.One, 1f);

            AnimationClip Says(string parameter, float value) =>
                fx.Clip(parameter + " = " + value.ToString(System.Globalization.CultureInfo.InvariantCulture), clip => clip.Parameter(parameter, value));

            // ---------------------------------------------------------------- which rays are cast
            var mePath = FeaturePrefab.PathTo(_root, _me);
            var sightPath = Options.Sight ? FeaturePrefab.PathTo(_root, _sight) : null;
            AnimationClip Cast(string label, bool me, bool sight) => fx.Clip(prefix + " cast " + label, clip =>
            {
                clip.Constant(mePath, typeof(VRCRaycast), "m_Enabled", me ? 1f : 0f);
                if (sightPath != null) clip.Constant(sightPath, typeof(VRCRaycast), "m_Enabled", sight ? 1f : 0f);
            });

            var aiming = fx.Layer(title + " Aim");
            var none = aiming.State("Off", Cast("nothing", false, false));
            // The wearer's own body is the one thing their pointer cannot be on.
            var mine = aiming.State("Mine", Cast("for the wearer", false, true));
            var theirs = aiming.State("Theirs", Cast("for a viewer", true, true));
            aiming.Any(none).IfFalse(Aim);
            aiming.Any(mine).IfTrue(Aim).IfTrue(IsLocal);
            aiming.Any(theirs).IfTrue(Aim).IfFalse(IsLocal);

            // ---------------------------------------------------------------- is the pointer on this viewer
            var pointed = Audience.Others.And(Audience.WhenTrue(Aim)).And(Audience.WhenTrue(names.MeHit));
            if (Options.Sight)
            {
                // How much nearer the viewer is than anything else on the ray: a sum, in one frame.
                fx.Bool(names.SightHit).Float(names.SightRatio).Float(names.Gap);
                var gap = fx.Direct(prefix + " gap", names.One, Says(names.Gap, 1f), Says(names.Gap, -1f));
                var children = gap.children;
                children[0].directBlendParameter = names.SightRatio;
                children[1].directBlendParameter = names.MeRatio;
                gap.children = children;
                fx.Layer(title + " Sense").State("Sensing", gap);
                pointed = pointed.And(Audience.WhenAbove(names.Gap, -Options.Slack / Options.Reach));
            }

            AnimationClip Answer(bool on) => fx.Clip(prefix + (on ? " pointed at" : " not pointed at"), clip =>
            {
                clip.Parameter(names.Pointed, on ? 1f : 0f);
                // Without the latch, being pointed at is being selected.
                if (!Options.Latch) clip.Parameter(names.Selected, on ? 1f : 0f);
            });

            var point = pointed.Layer(fx, title + " Pointed", Answer(true), Answer(false));
            if (!Options.Latch)
            {
                point.For.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, names.IsSelected, 1f, localOnly: false));
                point.Rest.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, names.IsSelected, 0f, localOnly: false));
            }
            else
            {
                AddLatch(fx, title);
            }

            if (Options.Sight) AddReticle(fx, title);
            if (Options.Latch && Options.Gestures)
            {
                fx.Bool(names.Hands, true).Int("GestureLeft").Int("GestureRight");
                AddButton(fx, title + " Mark Button", "GestureRight", names.Mark);
                AddButton(fx, title + " Unmark Button", "GestureLeft", names.Unmark);
            }
        }

        private void AddLatch(ControllerBuilder fx, string title)
        {
            var names = Names;
            var prefix = names.Prefix;
            var timing = Options.Timing;
            fx.Bool(names.Mark).Bool(names.Unmark).Bool(names.Clear).Bool(names.ClearAsk)
                .Float(names.Fill, -timing.DecayRate).Float(names.Drain, -timing.DecayRate).Float(names.Level);

            // ---------------------------------------------------------------- the pace
            AnimationClip Pace(string label, float fill, float drain) => fx.Clip(prefix + " pace " + label,
                clip => clip.Parameter(names.Fill, fill).Parameter(names.Drain, drain));

            // Both buttons at once ask for nothing.
            var marking = Pointed.And(Audience.WhenTrue(names.Mark)).And(Audience.WhenFalse(names.Unmark));
            var unmarking = Pointed.And(Audience.WhenTrue(names.Unmark)).And(Audience.WhenFalse(names.Mark));
            var drive = fx.Layer(title + " Drive");
            var idle = drive.State("Idle", Pace("idle", -timing.DecayRate, -timing.DecayRate));
            var up = drive.State("Marking", Pace("marking", timing.FillRate, -timing.DecayRate));
            var down = drive.State("Unmarking", Pace("unmarking", -timing.DecayRate, timing.FillRate));
            idle.To(up).For(marking);
            idle.To(down).For(unmarking);
            up.To(idle).For(marking.Not());
            down.To(idle).For(unmarking.Not());

            // ---------------------------------------------------------------- the level
            // One second from empty to full; the pace is the state's speed, and below nought the
            // clip runs backwards.
            var filling = fx.Clip(prefix + " filling", clip => clip
                .Parameter(names.Level, AnimationCurve.Linear(0f, 0f, 1f, 1f)).Parameter(names.Selected, AnimationCurve.Constant(0f, 1f, 0f)));
            var draining = fx.Clip(prefix + " draining", clip => clip
                .Parameter(names.Level, AnimationCurve.Linear(0f, 1f, 1f, 0f)).Parameter(names.Selected, AnimationCurve.Constant(0f, 1f, 1f)));
            AnimationClip Rest(bool selected) => fx.Clip(prefix + (selected ? " selected" : " not selected"), clip => clip
                .Parameter(names.Level, selected ? 1f : 0f).Parameter(names.Selected, selected ? 1f : 0f));

            var latch = fx.Layer(title + " Latch");
            var off = latch.State("Off", Rest(false));
            var fill = latch.State("Filling", filling).SpeedFrom(names.Fill);
            var on = latch.State("On", Rest(true));
            var drain = latch.State("Draining", draining).SpeedFrom(names.Drain);

            off.To(fill).Greater(names.Fill, LatchTiming.Still);
            fill.To(on).Greater(names.Level, 1f - LatchTiming.Edge);
            fill.To(off).Less(names.Level, LatchTiming.Edge).Less(names.Fill, -LatchTiming.Still);
            on.To(drain).Greater(names.Drain, LatchTiming.Still);
            drain.To(off).Less(names.Level, LatchTiming.Edge);
            drain.To(on).Greater(names.Level, 1f - LatchTiming.Edge).Less(names.Drain, -LatchTiming.Still);
            latch.Any(off).IfTrue(names.Clear);

            // The same answer as a bool, for animators written against VRLabs' prefab.
            on.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, names.IsSelected, 1f, localOnly: false));
            off.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, names.IsSelected, 0f, localOnly: false));

            // ---------------------------------------------------------------- the clear pulse
            // The wearer's client times it, so a tap of any length clears everyone.
            var clear = fx.Layer(title + " Clear");
            var waiting = clear.State("Idle");
            var raised = clear.State("Raised", fx.Clip(prefix + " clear pulse", clip => clip.Hold(ClearSeconds)));
            var lowered = clear.State("Lowered");
            raised.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, names.Clear, 1f, localOnly: true));
            lowered.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, names.Clear, 0f, localOnly: true));
            waiting.To(raised).IfTrue(IsLocal).IfTrue(names.ClearAsk);
            raised.To(lowered).AfterTime(1f);
            lowered.To(waiting).IfFalse(names.ClearAsk);
        }

        /// <summary>
        /// The wearer's marker: a ring where the pointer lands, brackets
        /// round it on a person, and a disc in it once a mark (green) or an
        /// unmark (orange) has been held for long enough to have taken.
        /// </summary>
        private void AddReticle(ControllerBuilder fx, string title)
        {
            var names = Names;
            var prefix = names.Prefix;
            fx.Bool(names.OnPerson).Bool(names.SightHit).Float(names.SightRatio);

            // The same size in view at any distance: the ray's hit ratio picks the frame.
            var sizePath = FeaturePrefab.PathTo(_root, _size);
            var sizes = fx.Clip(prefix + " reticle size", clip => PopToggle.Scale(clip, sizePath,
                AnimationCurve.Linear(0f, ReticleSmallest, 1f, ReticleSmallest + ReticlePerMetre * Options.Reach)));
            fx.Layer(title + " Reticle Size").State("Size", sizes).MotionTime(names.SightRatio);

            var still = 1f / 60f;
            AnimationClip Shape(string label, AnimationCurve ring, AnimationCurve brackets, AnimationCurve marked, AnimationCurve unmarked) =>
                fx.Clip(prefix + " reticle " + label, clip =>
                {
                    PopToggle.Scale(clip, FeaturePrefab.PathTo(_root, _ring), ring);
                    PopToggle.Scale(clip, FeaturePrefab.PathTo(_root, _lock), brackets);
                    PopToggle.Scale(clip, FeaturePrefab.PathTo(_root, _marked), marked);
                    PopToggle.Scale(clip, FeaturePrefab.PathTo(_root, _unmarked), unmarked);
                });
            AnimationCurve At(float scale) => AnimationCurve.Constant(0f, still, scale);

            var layer = fx.Layer(title + " Reticle");
            var hidden = layer.State("Hidden", Shape("hidden", At(0f), At(0f), At(0f), At(0f)));
            var nothing = layer.State("On Nothing", Shape("on nothing", At(1f), At(0f), At(0f), At(0f)));
            var person = layer.State("On Someone", Shape("on someone", At(1f), At(1f), At(0f), At(0f)));
            layer.Any(hidden).IfFalse(IsLocal).Or().IfFalse(Aim);
            hidden.To(nothing).IfTrue(IsLocal).IfTrue(Aim);

            var onSomeone = Audience.WhenTrue(names.OnPerson).And(Audience.WhenTrue(names.SightHit));
            nothing.To(person).For(onSomeone);
            person.To(nothing).For(onSomeone.Not());
            if (!Options.Latch) return;

            // The brackets close in for as long as the confirmation takes.
            var closing = Options.Timing.ConfirmAfter;
            var holding = layer.State("Holding", Shape("holding", At(1f),
                AnimationCurve.Linear(0f, 1.5f, closing, 1f), At(0f), At(0f)));
            var marked = layer.State("Marked", Shape("marked", At(1f), At(1f),
                PopToggle.Overshoot(0f, 1f, PopToggle.AppearSeconds), At(0f)));
            var unmarked = layer.State("Unmarked", Shape("unmarked", At(1f), At(1f), At(0f),
                PopToggle.Overshoot(0f, 1f, PopToggle.AppearSeconds)));

            var asking = Audience.WhenTrue(names.Mark).And(Audience.WhenFalse(names.Unmark))
                .Or(Audience.WhenTrue(names.Unmark).And(Audience.WhenFalse(names.Mark)));
            person.To(holding).For(asking);
            // Any break starts it again: the confirmation is the harder of the two to get.
            holding.To(nothing).For(onSomeone.Not());
            holding.To(person).For(asking.Not());
            holding.To(marked).AfterTime(1f).IfTrue(names.Mark);
            holding.To(unmarked).AfterTime(1f).IfTrue(names.Unmark);
            foreach (var (done, button) in new[] { (marked, names.Mark), (unmarked, names.Unmark) })
            {
                done.To(nothing).For(onSomeone.Not());
                done.To(person).IfFalse(button);
            }
        }

        /// <summary>
        /// A fist as a button, on the wearer's client: the synced bit goes
        /// up when the hand closes and down when it opens. A hand that is
        /// already a fist when aiming starts has to open first.
        /// </summary>
        private void AddButton(ControllerBuilder fx, string layerName, string gesture, string parameter)
        {
            var names = Names;
            var layer = fx.Layer(layerName);
            var wait = layer.State("Wait");
            var ready = layer.State("Ready");
            var held = layer.State("Held");
            var released = layer.State("Released");
            held.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, parameter, 1f, localOnly: true));
            released.Behaviour<VRCAvatarParameterDriver>(driver => Set(driver, parameter, 0f, localOnly: true));
            wait.To(ready).IfTrue(IsLocal).IfTrue(Aim).IfTrue(names.Hands).NotEqual(gesture, 1);
            ready.To(held).Equal(gesture, 1);
            ready.To(wait).IfFalse(Aim).Or().IfFalse(names.Hands);
            held.To(released).NotEqual(gesture, 1).Or().IfFalse(Aim).Or().IfFalse(names.Hands);
            released.To(wait).AfterTime(1f);
        }

        private static void Set(VRCAvatarParameterDriver driver, string parameter, float value, bool localOnly)
        {
            driver.localOnly = localOnly;
            driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>
            {
                new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = parameter, value = value },
            };
        }

        /// <summary>
        /// The selector's expression parameters, for the feature's Modular
        /// Avatar declaration: the synced bits (one without the latch, four
        /// with it, one fewer if it aims by a parameter it was given), the
        /// wearer's own two, and the rest each client's own.
        /// </summary>
        public IEnumerable<ParameterConfig> Parameters()
        {
            var names = Names;
            if (string.IsNullOrEmpty(Options.AimParameter)) yield return FeaturePrefab.SyncedBool(names.Aim);
            if (Options.Latch)
            {
                yield return FeaturePrefab.SyncedBool(names.Mark);
                yield return FeaturePrefab.SyncedBool(names.Unmark);
                yield return FeaturePrefab.SyncedBool(names.Clear);
                yield return Mine(names.ClearAsk, false, saved: false);
                if (Options.Gestures) yield return Mine(names.Hands, true, saved: true);
                foreach (var name in new[] { names.Level })
                    yield return Own(name, 0f);
                yield return Own(names.Fill, -Options.Timing.DecayRate);
                yield return Own(names.Drain, -Options.Timing.DecayRate);
            }

            foreach (var name in new[] { names.MeHit, names.MeRatio, names.Pointed, names.Selected, names.IsSelected })
                yield return Own(name, 0f);
            yield return Own(names.One, 1f);
            if (!Options.Sight) yield break;
            foreach (var name in new[] { names.SightHit, names.SightRatio, names.Gap, names.OnPerson })
                yield return Own(name, 0f);
        }

        /// <summary>A parameter the menu or the wearer's client sets and nobody else hears of.</summary>
        private static ParameterConfig Mine(string name, bool defaultValue, bool saved)
        {
            return new ParameterConfig
            {
                nameOrPrefix = name, syncType = ParameterSyncType.Bool, localOnly = true, saved = saved,
                defaultValue = defaultValue ? 1f : 0f, hasExplicitDefaultValue = true,
            };
        }

        /// <summary>A parameter that lives in the animator alone, on every client separately.</summary>
        private static ParameterConfig Own(string name, float defaultValue)
        {
            return new ParameterConfig
            {
                nameOrPrefix = name, syncType = ParameterSyncType.NotSynced, localOnly = true,
                defaultValue = defaultValue, hasExplicitDefaultValue = true,
            };
        }

        /// <summary>
        /// Puts the selector's controls on the menu as children of
        /// <paramref name="folder"/>, which is left for the caller to make
        /// a submenu of (or to add controls of its own to).
        /// </summary>
        public void AddMenu(GameObject folder)
        {
            var names = Names;
            if (string.IsNullOrEmpty(Options.AimParameter))
                FeaturePrefab.MenuToggle(FeaturePrefab.Child(folder, "Menu Aim"), "Aim", "target", names.Aim);
            if (!Options.Latch) return;

            // Held: a mark takes as long as the pointer has to rest on someone.
            FeaturePrefab.MenuButton(FeaturePrefab.Child(folder, "Menu Mark"), "Mark (hold)", "ping", names.Mark);
            FeaturePrefab.MenuButton(FeaturePrefab.Child(folder, "Menu Unmark"), "Unmark (hold)", "back", names.Unmark);
            Local(FeaturePrefab.Child(folder, "Menu Clear"), saved: false,
                holder => FeaturePrefab.MenuButton(holder, "Clear all", "reset", names.ClearAsk));
            if (Options.Gestures)
            {
                Local(FeaturePrefab.Child(folder, "Menu Hands"), saved: true,
                    holder => FeaturePrefab.MenuToggle(holder, "Fists as buttons", "gestures", names.Hands));
            }
        }

        private static void Local(GameObject holder, bool saved, Action<GameObject> add)
        {
            add(holder);
            var item = holder.GetComponent<ModularAvatarMenuItem>();
            item.isSynced = false;
            item.isSaved = saved;
        }
    }
}
