using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;
using Wirenook.Assets.Editor;
using Wirenook.SelectiveAnimation.Core;

namespace Wirenook.SelectiveAnimation.Editor
{
    /// <summary>
    /// Generates the package's prefabs and animators. Everything under
    /// Generated/ and Prefabs/ is rebuilt in place by <see cref="Rebuild"/>;
    /// the source is this folder.
    /// </summary>
    public static class SelectiveAnimationBuild
    {
        public const string Package = "Packages/net.wirenook.selective-animation";
        private const string Generated = Package + "/Generated";
        private const string Prefabs = Package + "/Prefabs";

        /// <summary>Aim, a reticle, mark, unmark and clear: the whole selector.</summary>
        public const string SelectorPrefab = Prefabs + "/Wirenook Selective Animation.prefab";

        /// <summary>One ray and one synced bit: selected is pointed at, as in VRLabs' prefab.</summary>
        public const string PointerPrefab = Prefabs + "/Wirenook Selective Pointer.prefab";

        /// <summary>Membership of the circle named "Wirenook", and nothing else.</summary>
        public const string CirclePrefab = Prefabs + "/Wirenook Circle.prefab";

        /// <summary>The selector, a circle and five lamps that show what each client has worked out.</summary>
        public const string ProbePrefab = Prefabs + "/Wirenook Selective Probe.prefab";

        public const string SelectorController = Generated + "/selective-animation-fx.controller";
        public const string PointerController = Generated + "/selective-pointer-fx.controller";
        public const string ProbeController = Generated + "/selective-probe-fx.controller";

        /// <summary>The circle the sample prefab joins.</summary>
        public const string SampleCircle = "Wirenook";

        /// <summary>The circle two probes find each other by.</summary>
        public const string ProbeCircle = "Probe";

        /// <summary>Synced bool: the probe's lamps are out.</summary>
        public const string ProbeShown = "SelectiveProbe/Shown";

        /// <summary>Bool, each client's own, set by a parameter driver there: did the driver run on this client?</summary>
        public const string ProbeDriven = "SelectiveProbe/Driven";

        /// <summary>Synced bool of the probe that does nothing but light a lamp.</summary>
        public const string ProbeSynced = "SelectiveProbe/Synced";

        /// <summary>
        /// Synced bool of the probe's experiment: every renderer the avatar
        /// has is switched off for everyone but the wearer, the way that
        /// can leave it unable to come back.
        /// </summary>
        public const string ProbeStrand = "SelectiveProbe/Strand";

        /// <summary>
        /// What the name of a layer starts with when it is there to find
        /// out what VRChat does, and may do what no feature should: an
        /// avatar's checks leave such a layer out of what they hold a build
        /// to.
        /// </summary>
        public const string ExperimentLayerPrefix = "Experiment: ";

        /// <summary>
        /// The probe's lamps, left to right as the wearer faces: the bone
        /// that carries the lit ball, and its colour.
        /// </summary>
        public static readonly (string Name, string Swatch)[] Lamps =
        {
            ("Control", "glow-white"),
            ("Pointed", "glow-cyan"),
            ("Selected", "glow-green"),
            ("Circle", "glow-magenta"),
            ("Driver", "glow-orange"),
            ("Synced", "glow-warm"),
            ("Others", "glow-lavender"),
        };

        private const float LampSpacing = 0.09f;
        private const float LampRadius = 0.03f;

        /// <summary>Checks the generated prefabs and animators as far as the editor can; see <see cref="SelectiveCheck"/>.</summary>
        [MenuItem("Tools/Wirenook/Selective Animation/Verify")]
        public static string Verify()
        {
            var report = SelectiveCheck.Run();
            Debug.Log("[selective-animation] " + report);
            return report;
        }

        [MenuItem("Tools/Wirenook/Selective Animation/Rebuild")]
        public static void Rebuild()
        {
            Circle.Prepare();
            SelectorFeature();
            PointerFeature();
            CircleFeature();
            Probe();
            AssetDatabase.SaveAssets();
            Debug.Log("[selective-animation] Rebuilt prefabs and animators.");
        }

        /// <summary>The options the full selector prefab and the probe are built with.</summary>
        public static SelectorOptions Full() => new SelectorOptions();

        /// <summary>The options the pointer prefab is built with.</summary>
        public static SelectorOptions PointerOnly() => new SelectorOptions { Latch = false, Sight = false, Gestures = false };

        private static void SelectorFeature()
        {
            FeaturePrefab.Edit(SelectorPrefab, root =>
            {
                var selector = Selector.Configure(root, Full(), Generated + "/selective-animation-reticle.asset");
                var fx = ControllerBuilder.Rebuild(SelectorController);
                selector.AddLayers(fx);
                fx.Save();

                FeaturePrefab.Merge(root, fx.Controller);
                FeaturePrefab.Parameters(root, selector.Parameters().ToArray());
                FeaturePrefab.InstallMenu(root);
                FeaturePrefab.MenuFolder(root, "Select", "choose");
                selector.AddMenu(root);
                FeaturePrefab.Describe(root, "selective-animation", "Selective animation", "target", "selective animation", 5,
                    joinAvatarMesh: true);
            });
        }

        private static void PointerFeature()
        {
            FeaturePrefab.Edit(PointerPrefab, root =>
            {
                var selector = Selector.Configure(root, PointerOnly(), null);
                var fx = ControllerBuilder.Rebuild(PointerController);
                selector.AddLayers(fx);
                fx.Save();

                FeaturePrefab.Merge(root, fx.Controller);
                FeaturePrefab.Parameters(root, selector.Parameters().ToArray());
                FeaturePrefab.InstallMenu(root);
                // One control, so no folder: the toggle is the menu item.
                FeaturePrefab.MenuToggle(root, "Point", "aim", selector.Names.Aim);
                FeaturePrefab.Describe(root, "selective-pointer", "Selective pointer", "target", "selective animation", 5);
            });
        }

        private static void CircleFeature()
        {
            FeaturePrefab.Edit(CirclePrefab, root =>
            {
                var circle = Circle.Configure(root, SampleCircle);
                FeaturePrefab.Parameters(root, circle.Parameters().ToArray());
                FeaturePrefab.Describe(root, "circle", "Circle", "ring", "circle", 5);
            });
        }

        /// <summary>
        /// The package's own test rig, to be worn in VRChat with a friend
        /// watching. Five balls stand over the wearer's head, dark until
        /// lit, each lit separately on each viewer's client:
        ///
        ///   white    for everyone, by a synced bit: animations play at all
        ///   cyan     for whoever the pointer is on
        ///   green    for whoever is selected
        ///   magenta  for whoever is wearing a probe too
        ///   orange   where a parameter driver has run
        ///   warm     for everyone, while the wearer has "Synced lamp" on:
        ///            a synced bool by itself reaches other clients
        ///   lavender for everyone but the wearer: IsLocal by itself is
        ///            false on other clients and true on the wearer's
        ///
        /// The wearer sees their own white, orange and yellow and never
        /// their own cyan, green, magenta or violet. What a friend sees
        /// answers, in order: does the ray against PlayerLocal run on a
        /// viewer's client; does the latch hold; do a local-only sender and
        /// an unsynced receiver meet at the world's origin; do drivers run
        /// on a remote copy; do synced bools arrive; is IsLocal what it
        /// should be.
        ///
        /// And one experiment, "Strand me": for everyone but the wearer it
        /// switches off every renderer the avatar has, lamps and all, the
        /// way hiding was first done. Switched on and off again while a
        /// friend watches, it answers whether VRChat goes on running the
        /// animator of an avatar that has nothing in view: if the avatar
        /// comes back, it does; if it stays gone (until the friend hides
        /// and shows the avatar, or the wearer changes into it again), it
        /// does not, and anything that hides an avatar has to do it without
        /// switching the last renderer off, as the invisible switch of
        /// net.wirenook.adventure-tools does.
        /// </summary>
        private static void Probe()
        {
            FeaturePrefab.Edit(ProbePrefab, root =>
            {
                // A test rig is worn to be looked at, on every platform, and its lamps bring the material anyway.
                var options = Full();
                options.Paint = new ShapePaint();
                var selector = Selector.Configure(root, options, Generated + "/selective-probe-reticle.asset");
                var circle = Circle.Configure(root, ProbeCircle);

                // Over the head, upright whichever way the head bone's axes point.
                var mount = FeaturePrefab.Child(root, "Lamps");
                FeaturePrefab.AttachToBone(mount, HumanBodyBones.Head);
                mount.GetComponent<ModularAvatarBoneProxy>().attachmentMode = BoneProxyAttachmentMode.AsChildKeepRotation;
                var row = FeaturePrefab.Child(mount, "Row");
                row.transform.localPosition = new Vector3(0f, 0.42f, 0f);
                row.transform.localScale = Vector3.one;

                var shapes = new SkinnedShapes();
                var lit = new Dictionary<string, Transform>();
                for (var index = 0; index < Lamps.Length; index++)
                {
                    var place = new Vector3((index - (Lamps.Length - 1) * 0.5f) * LampSpacing, 0f, 0f);
                    // The dark ball is the lamp; the lit one is a little larger and swallows it.
                    var socket = FeaturePrefab.Child(row, Lamps[index].Name + " Socket");
                    socket.transform.localPosition = place;
                    shapes.Ball(socket.transform, "grey-dark", LampRadius, 3, 6);
                    var bulb = FeaturePrefab.Child(mount, Lamps[index].Name);
                    bulb.transform.localPosition = row.transform.localPosition + place;
                    bulb.transform.localScale = Vector3.one;
                    shapes.Ball(bulb.transform, Lamps[index].Swatch, LampRadius * 1.25f, 3, 6);
                    lit[Lamps[index].Name] = bulb.transform;
                }

                shapes.Build(root, "Lamp Shapes", Generated + "/selective-probe-lamps.asset");

                var fx = ControllerBuilder.Rebuild(ProbeController);
                selector.AddLayers(fx);
                fx.Bool(ProbeShown, true).Bool(ProbeDriven);

                AnimationClip Scaled(Transform bone, bool shown) => fx.Clip(
                    "probe " + bone.name + (shown ? " shown" : " hidden"),
                    clip => PopToggle.Scale(clip, FeaturePrefab.PathTo(root, bone), AnimationCurve.Constant(0f, 1f / 60f, shown ? 1f : 0f)));

                var shown = Audience.WhenTrue(ProbeShown);
                shown.Layer(fx, "Probe Lamps", Scaled(row.transform, true), Scaled(row.transform, false));

                void Lamp(string name, Audience audience) =>
                    audience.And(shown).Layer(fx, "Probe " + name, Scaled(lit[name], true), Scaled(lit[name], false));

                Lamp("Control", Audience.Everyone);
                Lamp("Pointed", selector.Pointed);
                Lamp("Selected", selector.Selected);
                // Peers, not members: the wearer's own lamp stays dark, so a lit one is the mechanism at work.
                Lamp("Circle", circle.Peers);
                Lamp("Driver", Audience.WhenTrue(ProbeDriven));
                Lamp("Synced", Audience.WhenTrue(ProbeSynced));
                Lamp("Others", Audience.Others);

                // The driver under test: not local only, writing a parameter that is not synced.
                var driving = shown.Layer(fx, "Probe Driver", null, null);
                driving.For.Behaviour<VRCAvatarParameterDriver>(driver => Drive(driver, 1f));
                driving.Rest.Behaviour<VRCAvatarParameterDriver>(driver => Drive(driver, 0f));

                // The experiment: everything off for everyone else, by the renderers themselves.
                var everything = FeaturePrefab.AvatarRenderers(root);
                var everythingPath = FeaturePrefab.PathTo(root, everything.transform);
                AnimationClip Switched(bool on) => fx.Clip("probe everything " + (on ? "on" : "off"),
                    clip => clip.Constant(everythingPath, typeof(SkinnedMeshRenderer), "m_Enabled", on ? 1f : 0f));
                Audience.WhenTrue(ProbeStrand).And(Audience.Others).Layer(fx, ExperimentLayerPrefix + "Strand", Switched(false), Switched(true));
                fx.Save();

                FeaturePrefab.Merge(root, fx.Controller);
                FeaturePrefab.Parameters(root, selector.Parameters().Concat(circle.Parameters()).Concat(new[]
                {
                    FeaturePrefab.SyncedBool(ProbeShown, defaultValue: true),
                    FeaturePrefab.SyncedBool(ProbeSynced),
                    FeaturePrefab.SyncedBool(ProbeStrand),
                    new ParameterConfig { nameOrPrefix = ProbeDriven, syncType = ParameterSyncType.NotSynced, localOnly = true },
                }).ToArray());
                FeaturePrefab.InstallMenu(root);
                FeaturePrefab.MenuFolder(root, "Selective Probe", "probe");
                FeaturePrefab.MenuToggle(FeaturePrefab.Child(root, "Menu Lamps"), "Lamps", "lamps", ProbeShown);
                FeaturePrefab.MenuToggle(FeaturePrefab.Child(root, "Menu Synced"), "Synced lamp", "lamp-synced", ProbeSynced);
                FeaturePrefab.MenuToggle(FeaturePrefab.Child(root, "Menu Strand"), "Strand me", "strand", ProbeStrand);
                selector.AddMenu(root);
                // Its menu folder's icon, which also stands for it on an avatar's picture.
                FeaturePrefab.Describe(root, "selective-probe", "Selective animation probe", "probe", "selective animation", 5,
                    joinAvatarMesh: true);
            });
        }

        private static void Drive(VRCAvatarParameterDriver driver, float value)
        {
            driver.localOnly = false;
            driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>
            {
                new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = ProbeDriven, value = value },
            };
        }
    }
}
