using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using Wirenook.Assets;
using Wirenook.SelectiveAnimation.Core;

namespace Wirenook.SelectiveAnimation.Editor
{
    /// <summary>
    /// Checks what the editor can run. The rays and the contacts only work
    /// in the VRChat client, so this plays their part: it gives the
    /// generated animators the values a client would (the pointer is on
    /// this viewer, something is in the way, the wearer holds "mark") and
    /// holds what they decide against <see cref="LatchModel"/>, frame by
    /// frame. It also checks the prefabs are wired as the design says:
    /// which layers each ray is cast against, which contacts are local
    /// only, how many bits are synced.
    ///
    /// What it cannot check is the premise: that a ray against PlayerLocal
    /// hits on the pointed-at viewer's client, and that a local-only sender
    /// meets an unsynced receiver. The probe prefab is for that.
    /// </summary>
    public static class SelectiveCheck
    {
        private const float Frame = 1f / 72f;

        /// <summary>Frames the animator may trail the model by: each hand-over between layers costs one.</summary>
        private const int Lag = 6;

        /// <returns>A report ending in "ok" or listing what failed.</returns>
        public static string Run()
        {
            var problems = new List<string>();
            var text = new StringBuilder();

            SelectorWiring(SelectiveAnimationBuild.SelectorPrefab, SelectiveAnimationBuild.Full(), 4, problems, text);
            SelectorWiring(SelectiveAnimationBuild.PointerPrefab, SelectiveAnimationBuild.PointerOnly(), 1, problems, text);
            var probe = SelectiveAnimationBuild.Full();
            probe.Paint = new ShapePaint();
            SelectorWiring(SelectiveAnimationBuild.ProbePrefab, probe, 7, problems, text);
            CircleWiring(SelectiveAnimationBuild.CirclePrefab, SelectiveAnimationBuild.SampleCircle, problems);
            CircleWiring(SelectiveAnimationBuild.ProbePrefab, SelectiveAnimationBuild.ProbeCircle, problems);

            Aims(problems);
            Latch(problems, text);
            Live(problems);
            Reticle(problems);
            Lamps(problems);

            text.Append(problems.Count == 0 ? "ok" : "FAILED\n  " + string.Join("\n  ", problems));
            return text.ToString();
        }

        // -------------------------------------------------------------------- wiring

        private static void SelectorWiring(string prefabPath, SelectorOptions options, int syncedBits, List<string> problems, StringBuilder text)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                problems.Add("missing " + prefabPath);
                return;
            }

            var names = new SelectorNames(options.Prefix);
            var label = prefab.name + ": ";
            var rays = prefab.GetComponentsInChildren<VRCRaycast>(true);
            if (rays.Length != (options.Sight ? 2 : 1)) problems.Add(label + rays.Length + " raycasts");

            var me = rays.FirstOrDefault(ray => ray.Parameter == names.Me);
            if (me == null) problems.Add(label + "no ray writes " + names.Me);
            else
            {
                Ray(me, 1 << Selector.PlayerLocalLayer, options, label + "the ray against the viewer: ", problems);
                var world = SdkWorldLayers(me);
                if (world != 0)
                {
                    text.AppendLine(label + "the SDK's own world layers are 0x" + world.ToString("X8"));
                    if (world != Selector.WorldLayers)
                        problems.Add(label + "Selector.WorldLayers is 0x" + Selector.WorldLayers.ToString("X8") + " but the SDK's \"Hit Worlds\" is 0x" + world.ToString("X8"));
                }
            }

            var sight = rays.FirstOrDefault(ray => ray.Parameter == names.Sight);
            if (options.Sight)
            {
                if (sight == null) problems.Add(label + "no ray writes " + names.Sight);
                else
                {
                    Ray(sight, Selector.WorldLayers | (1 << Selector.PlayerLayer), options, label + "the ray against everything else: ", problems);
                    if (me != null && (sight.transform.parent != me.transform.parent ||
                                       Quaternion.Angle(sight.transform.localRotation, me.transform.localRotation) > 0.01f ||
                                       (sight.transform.localPosition - me.transform.localPosition).magnitude > 0.0001f))
                        problems.Add(label + "the two rays do not leave from one place; their hit ratios cannot be compared");
                    if (sight.ResultTransform == null || sight.ResultTransform.IsChildOf(sight.transform.parent))
                        problems.Add(label + "the reticle has to be outside the mount, or the head drags it about");
                    if (!sight.ApplyRotation) problems.Add(label + "the reticle does not lie on what it lands on");

                    var touch = sight.ResultTransform != null ? sight.ResultTransform.GetComponentInChildren<VRCContactReceiver>(true) : null;
                    if (touch == null) problems.Add(label + "nothing tells the wearer the reticle is on someone");
                    else
                    {
                        if (!touch.localOnly) problems.Add(label + "the reticle's receiver is not local only, so it counts for rank");
                        if (touch.allowSelf || !touch.allowOthers) problems.Add(label + "the reticle's receiver answers to the wrong bodies");
                        if (touch.parameter != names.OnPerson) problems.Add(label + "the reticle's receiver writes " + touch.parameter);
                    }
                }
            }

            // The rays leave from an object that follows the head, not from one under it.
            var mount = me != null ? me.transform.parent : null;
            var follow = mount != null ? mount.GetComponent<VRCParentConstraint>() : null;
            if (follow == null || follow.Sources.Count != 1 || follow.Sources[0].SourceTransform == null)
                problems.Add(label + "the mount follows nothing");
            else if (!follow.Locked || !follow.IsActive || follow.FreezeToWorld)
                problems.Add(label + "the mount's constraint would not move it");
            if (mount != null && mount.GetComponentInParent<ModularAvatarBoneProxy>(true) != null)
                problems.Add(label + "the mount is moved under a bone; under the head it would be shrunk out of the wearer's view");

            if (options.Sight)
            {
                var shapes = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(renderer => renderer.name == "Shapes");
                if (shapes == null) problems.Add(label + "the reticle has no mesh");
                else if ((shapes.GetComponent<WirenookPcOnly>() != null) != options.Paint.PcOnly)
                    problems.Add(label + "the reticle is " + (options.Paint.PcOnly ? "in" : "left out of") + " mobile builds, against its options");
            }

            var claims = prefab.GetComponentsInChildren<WirenookHandClaim>(true);
            if (claims.Length != (options.Gestures ? 2 : 0)) problems.Add(label + claims.Length + " hand claims");
            foreach (var claim in claims)
                if (claim.parameter != names.Aim) problems.Add(label + "a hand is claimed by " + claim.parameter);

            var declared = prefab.GetComponent<ModularAvatarParameters>();
            var synced = declared == null
                ? -1
                : declared.parameters.Where(parameter => !parameter.localOnly).Sum(parameter =>
                    parameter.syncType == ParameterSyncType.Bool ? 1 : parameter.syncType == ParameterSyncType.NotSynced ? 0 : 8);
            if (synced != syncedBits) problems.Add(label + synced + " synced bits, not " + syncedBits);
            text.AppendLine(label + rays.Length + " raycast(s), " + prefab.GetComponentsInChildren<VRCConstraintBase>(true).Length +
                            " constraint(s), " + prefab.GetComponentsInChildren<VRCContactReceiver>(true).Count(contact => !contact.localOnly) +
                            " contact(s) that count for rank, " + synced + " synced bit(s)");
        }

        /// <summary>The pointer from a hand, and a selector changed from one origin to the other in place.</summary>
        private static void Aims(List<string> problems)
        {
            var root = new GameObject("Selective Check") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                foreach (var aim in new[] { AimFrom.RightHand, AimFrom.Head, AimFrom.LeftHand })
                {
                    var options = new SelectorOptions { Aim = aim, Sight = false, Latch = false, Gestures = false };
                    Selector.Configure(root, options, null);
                    var mount = root.transform.Find("Selector/Mount");
                    var source = mount != null ? mount.GetComponent<VRCParentConstraint>().Sources[0].SourceTransform : null;
                    var proxy = source != null ? source.GetComponentInParent<ModularAvatarBoneProxy>(true) : null;
                    var want = aim == AimFrom.Head ? HumanBodyBones.Head : aim == AimFrom.LeftHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                    if (proxy == null || proxy.boneReference != want)
                        problems.Add("aiming from " + aim + ": the mount follows " + (proxy == null ? "nothing on a bone" : proxy.boneReference.ToString()));
                    if (root.GetComponentsInChildren<ModularAvatarBoneProxy>(true).Length != 1)
                        problems.Add("aiming from " + aim + ": the origin it had before was left behind");
                    var grip = root.GetComponentInChildren<WirenookHandGrip>(true);
                    if ((grip != null) != (aim != AimFrom.Head) || grip != null && grip.hand != want)
                        problems.Add("aiming from " + aim + ": the hand grip is wrong");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void Ray(VRCRaycast ray, int layers, SelectorOptions options, string label, List<string> problems)
        {
            if (ray.Version != VRCRaycast.RaycastComponentVersion.Version_1_1) problems.Add(label + "not version 1.1");
            if (ray.RaycastCollisionMode != VRCRaycast.CollisionMode.HitCustomLayers) problems.Add(label + "not on custom layers");
            if (ray.CustomCollisionLayers.value != layers)
                problems.Add(label + "cast against 0x" + ray.CustomCollisionLayers.value.ToString("X8") + ", not 0x" + layers.ToString("X8"));
            if (Mathf.Abs(ray.Distance - options.Reach) > 0.001f) problems.Add(label + "reaches " + ray.Distance + " m");
            if (ray.BehaviorOnMiss != VRCRaycast.MissBehavior.SnapToEnd) problems.Add(label + "a miss does not read as the far end");
            if (ray.ResultTransform == null) problems.Add(label + "no result transform");
            if (ray.enabled) problems.Add(label + "cast at rest; it should wait for aiming");
        }

        /// <summary>The layers the SDK casts "Hit Worlds" against, if it will say; 0 if not.</summary>
        private static int SdkWorldLayers(VRCRaycast ray)
        {
            try
            {
                var field = typeof(VRCRaycast).GetField("_worldLayerMask", BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic);
                if (field == null) return 0;
                var value = field.GetValue(field.IsStatic ? null : ray);
                return value is LayerMask mask ? mask.value : value is int number ? number : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static void CircleWiring(string prefabPath, string name, List<string> problems)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                problems.Add("missing " + prefabPath);
                return;
            }

            var label = prefab.name + ", circle " + name + ": ";
            var tag = CircleNames.Tag(name);
            var beacon = prefab.GetComponentsInChildren<VRCContactSender>(true).FirstOrDefault(sender => sender.collisionTags.Contains(tag));
            var watch = prefab.GetComponentsInChildren<VRCContactReceiver>(true).FirstOrDefault(receiver => receiver.collisionTags.Contains(tag));
            if (beacon == null || watch == null)
            {
                problems.Add(label + "a contact is missing");
                return;
            }

            if (!beacon.localOnly) problems.Add(label + "the beacon is on every client, so everyone would count as a member");
            if (watch.localOnly) problems.Add(label + "the watch is local only, so no other client would run it");
            if (watch.allowSelf || !watch.allowOthers) problems.Add(label + "the watch answers to the wrong avatars");
            if (watch.parameter != CircleNames.Seen(name)) problems.Add(label + "the watch writes " + watch.parameter);
            if (beacon.transform.parent != watch.transform.parent ||
                (beacon.transform.localPosition - watch.transform.localPosition).magnitude > 0.0001f)
                problems.Add(label + "the beacon and the watch are not in one place");

            var world = beacon.transform.parent;
            var origin = AssetDatabase.LoadAssetAtPath<GameObject>(Circle.OriginPrefab);
            foreach (var constraint in new VRCConstraintBase[] { world.GetComponent<VRCParentConstraint>(), world.GetComponent<VRCScaleConstraint>() })
            {
                if (constraint == null || constraint.Sources.Count != 1 || origin == null || constraint.Sources[0].SourceTransform != origin.transform)
                    problems.Add(label + "its contacts are not held at the world's origin");
                else if (!constraint.Locked || !constraint.IsActive)
                    problems.Add(label + "a constraint that holds it at the origin would not move it");
            }

            var declared = prefab.GetComponent<ModularAvatarParameters>();
            var seen = declared != null ? declared.parameters.FirstOrDefault(parameter => parameter.nameOrPrefix == CircleNames.Seen(name)) : default;
            if (seen.nameOrPrefix == null || seen.syncType != ParameterSyncType.NotSynced)
                problems.Add(label + CircleNames.Seen(name) + " has to be declared and not synced");
        }

        // -------------------------------------------------------------------- the animators, played

        /// <summary>A prefab with its generated controller on an animator of its own, stepped by hand.</summary>
        private sealed class Rig : IDisposable
        {
            private readonly GameObject _instance;
            private readonly Animator _animator;

            public Rig(string prefabPath, string controllerPath)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (prefab == null || controller == null) throw new InvalidOperationException("missing " + prefabPath + " or " + controllerPath);
                _instance = UnityEngine.Object.Instantiate(prefab);
                _instance.hideFlags = HideFlags.HideAndDontSave;
                _animator = _instance.AddComponent<Animator>();
                _animator.runtimeAnimatorController = controller;
                _animator.Rebind();
                _animator.Update(0f);
            }

            public void Set(string name, bool value) => _animator.SetBool(name, value);
            public void Set(string name, float value) => _animator.SetFloat(name, value);
            public float Float(string name) => _animator.GetFloat(name);
            public void Step(float seconds = Frame) => _animator.Update(seconds);

            public void Run(float seconds)
            {
                for (var time = 0f; time < seconds; time += Frame) Step();
            }

            public Transform Find(string name) =>
                _instance.GetComponentsInChildren<Transform>(true).First(transform => transform.name == name);

            public T Component<T>(Func<T, bool> which) where T : Component =>
                _instance.GetComponentsInChildren<T>(true).First(which);

            public void Dispose() => UnityEngine.Object.DestroyImmediate(_instance);
        }

        /// <summary>What reaches one viewer's client over time.</summary>
        private sealed class Act
        {
            public string Name;
            public float Seconds = 4f;
            public bool Wearer;
            public Func<float, bool> Aim = time => true;
            public Func<float, bool> MeHit = time => false;
            public Func<float, float> MeRatio = time => 0.3f;
            public Func<float, float> SightRatio = time => 1f;
            public Func<float, bool> Mark = time => false;
            public Func<float, bool> Unmark = time => false;
            public Func<float, bool> Clear = time => false;

            /// <summary>Whether the viewer has to end up selected, whatever the model says.</summary>
            public bool Expect;
        }

        private static Func<float, bool> Between(float from, float to) => time => time >= from && time < to;

        private static void Latch(List<string> problems, StringBuilder text)
        {
            var options = SelectiveAnimationBuild.Full();
            var names = new SelectorNames(options.Prefix);
            var timing = options.Timing;
            var reach = options.Reach;
            var acts = new[]
            {
                new Act { Name = "held on someone", MeHit = Between(0.2f, 2f), Mark = Between(0.5f, 1.5f), Expect = true },
                new Act { Name = "swept past", MeHit = Between(1f, 1f + timing.Dwell * 0.5f), Mark = Between(0f, 3f) },
                new Act { Name = "a tap of the button", MeHit = Between(0f, 4f), Mark = Between(1f, 1f + timing.Dwell * 0.4f) },
                new Act { Name = "someone in the way", MeHit = Between(0f, 4f), MeRatio = time => 0.5f, SightRatio = time => 0.3f, Mark = Between(0f, 4f) },
                new Act
                {
                    Name = "a chair in the way", MeHit = Between(0f, 4f), MeRatio = time => 0.5f,
                    SightRatio = time => 0.5f - options.Slack * 0.5f / reach, Mark = Between(0f, 4f), Expect = true,
                },
                new Act { Name = "the wearer's own copy", Wearer = true, MeHit = Between(0f, 4f), Mark = Between(0f, 4f) },
                new Act { Name = "not aiming", Aim = time => false, MeHit = Between(0f, 4f), Mark = Between(0f, 4f) },
                new Act { Name = "both buttons", MeHit = Between(0f, 4f), Mark = Between(0f, 4f), Unmark = Between(0f, 4f) },
                new Act { Name = "a flickering pointer", MeHit = time => time % 0.1f < 0.08f, Mark = Between(0f, 4f), Expect = true },
                new Act
                {
                    Name = "marked, then unmarked", Seconds = 6f, MeHit = Between(0f, 6f), Mark = Between(0.5f, 1.5f), Unmark = Between(3f, 4f),
                },
                new Act
                {
                    Name = "marked, then half unmarked", Seconds = 6f, MeHit = Between(0f, 6f), Mark = Between(0.5f, 1.5f),
                    Unmark = Between(3f, 3f + timing.Dwell * 0.4f), Expect = true,
                },
                new Act
                {
                    Name = "marked, then cleared", Seconds = 6f, MeHit = Between(0f, 2f), Mark = Between(0.5f, 1.5f),
                    Clear = Between(3f, 3f + Selector.ClearSeconds),
                },
            };

            foreach (var act in acts)
            {
                using (var rig = new Rig(SelectiveAnimationBuild.SelectorPrefab, SelectiveAnimationBuild.SelectorController))
                {
                    var model = new LatchModel(timing);
                    var flips = new List<int>();
                    var modelFlips = new List<int>();
                    var was = false;
                    var modelWas = false;
                    var frames = Mathf.RoundToInt(act.Seconds / Frame);
                    for (var frame = 0; frame < frames; frame++)
                    {
                        var time = frame * Frame;
                        var aim = act.Aim(time);
                        var hit = act.MeHit(time);
                        var meRatio = hit ? act.MeRatio(time) : 1f;
                        var sightRatio = act.SightRatio(time);
                        rig.Set("IsLocal", act.Wearer);
                        rig.Set(names.Aim, aim);
                        rig.Set(names.MeHit, hit);
                        rig.Set(names.MeRatio, meRatio);
                        rig.Set(names.SightRatio, sightRatio);
                        rig.Set(names.SightHit, sightRatio < 1f);
                        rig.Set(names.Mark, act.Mark(time));
                        rig.Set(names.Unmark, act.Unmark(time));
                        rig.Set(names.Clear, act.Clear(time));
                        rig.Step();

                        var pointed = !act.Wearer && aim && hit && sightRatio - meRatio > -options.Slack / reach;
                        model.Step(Frame, pointed, act.Mark(time), act.Unmark(time), act.Clear(time));

                        var selected = rig.Float(names.Selected) > 0.5f;
                        if (selected != was) flips.Add(frame);
                        if (model.Selected != modelWas) modelFlips.Add(frame);
                        was = selected;
                        modelWas = model.Selected;
                    }

                    var told = "\"" + act.Name + "\": ";
                    if (flips.Count != modelFlips.Count)
                    {
                        problems.Add(told + "the animator changed its mind " + flips.Count + " time(s), the model " + modelFlips.Count);
                        continue;
                    }

                    var worst = 0;
                    for (var flip = 0; flip < flips.Count; flip++) worst = Math.Max(worst, Math.Abs(flips[flip] - modelFlips[flip]));
                    if (worst > Lag) problems.Add(told + "the animator and the model are " + worst + " frames apart");
                    if (was != act.Expect) problems.Add(told + "ended " + (was ? "selected" : "not selected"));
                    if (!was && rig.Float(names.Level) > LatchTiming.Edge && act.Seconds - 1f > timing.Forgive)
                        problems.Add(told + "left a level of " + rig.Float(names.Level) + " behind");
                    text.AppendLine(told + (flips.Count == 0
                        ? "never selected"
                        : "selected at " + string.Join(", then changed at ", flips.Select(frame => (frame * Frame).ToString("0.00") + " s")) +
                          " (model: " + string.Join(", ", modelFlips.Select(frame => (frame * Frame).ToString("0.00") + " s")) + ")"));
                }
            }

            // Which rays are cast, and for whom.
            using (var rig = new Rig(SelectiveAnimationBuild.SelectorPrefab, SelectiveAnimationBuild.SelectorController))
            {
                var me = rig.Component<VRCRaycast>(ray => ray.Parameter == names.Me);
                var sight = rig.Component<VRCRaycast>(ray => ray.Parameter == names.Sight);
                foreach (var (aim, wearer, wantMe, wantSight) in new[]
                         {
                             (false, false, false, false), (true, false, true, true), (true, true, false, true), (false, true, false, false),
                         })
                {
                    rig.Set(names.Aim, aim);
                    rig.Set("IsLocal", wearer);
                    rig.Run(0.1f);
                    if (me.enabled != wantMe || sight.enabled != wantSight)
                        problems.Add((aim ? "aiming" : "not aiming") + (wearer ? ", the wearer" : ", a viewer") + ": rays cast are " +
                                     (me.enabled ? "me " : "") + (sight.enabled ? "sight" : ""));
                }
            }
        }

        /// <summary>Without the latch, selected is pointed at, and nothing lingers.</summary>
        private static void Live(List<string> problems)
        {
            var names = new SelectorNames(SelectiveAnimationBuild.PointerOnly().Prefix);
            using (var rig = new Rig(SelectiveAnimationBuild.PointerPrefab, SelectiveAnimationBuild.PointerController))
            {
                foreach (var (aim, wearer, hit, want) in new[]
                         {
                             (true, false, true, true), (true, false, false, false), (false, false, true, false),
                             (true, true, true, false), (true, false, true, true),
                         })
                {
                    rig.Set(names.Aim, aim);
                    rig.Set("IsLocal", wearer);
                    rig.Set(names.MeHit, hit);
                    rig.Run(0.1f);
                    var selected = rig.Float(names.Selected) > 0.5f;
                    var pointed = rig.Float(names.Pointed) > 0.5f;
                    if (selected != want || pointed != want)
                        problems.Add("pointer only, " + (aim ? "aiming" : "not aiming") + (wearer ? ", the wearer" : ", a viewer") +
                                     (hit ? ", hit" : ", missed") + ": selected is " + selected + ", pointed " + pointed);
                }
            }
        }

        private static void Reticle(List<string> problems)
        {
            var options = SelectiveAnimationBuild.Full();
            var names = new SelectorNames(options.Prefix);
            var confirm = options.Timing.ConfirmAfter;
            using (var rig = new Rig(SelectiveAnimationBuild.SelectorPrefab, SelectiveAnimationBuild.SelectorController))
            {
                var bones = new[] { "Ring", "Lock", "Marked", "Unmarked" }.ToDictionary(name => name, rig.Find);
                var size = rig.Find("Size");

                void Expect(string when, float ring, float brackets, float marked, float unmarked)
                {
                    var want = new Dictionary<string, float> { { "Ring", ring }, { "Lock", brackets }, { "Marked", marked }, { "Unmarked", unmarked } };
                    foreach (var pair in want)
                    {
                        var scale = bones[pair.Key].localScale.x;
                        // -1: anything from nothing to full, for a part that is on its way.
                        if (pair.Value < 0f) continue;
                        if (Mathf.Abs(scale - pair.Value) > 0.05f)
                            problems.Add("reticle, " + when + ": " + pair.Key + " is at " + scale.ToString("0.00") + ", not " + pair.Value);
                    }
                }

                rig.Set(names.SightRatio, 0.5f);
                rig.Set(names.Aim, true);
                rig.Set("IsLocal", false);
                rig.Run(0.2f);
                Expect("on someone else's client", 0f, 0f, 0f, 0f);

                rig.Set("IsLocal", true);
                rig.Run(0.2f);
                Expect("aiming at nothing", 1f, 0f, 0f, 0f);
                var wanted = 0.012f + 0.012f * options.Reach * 0.5f;
                if (Mathf.Abs(size.localScale.x - wanted) > 0.002f)
                    problems.Add("reticle: " + size.localScale.x + " m across the ring's radius at half its reach, not " + wanted);

                rig.Set(names.SightHit, true);
                rig.Set(names.OnPerson, true);
                rig.Run(0.2f);
                Expect("on someone", 1f, 1f, 0f, 0f);

                // Held, with a break: the count starts again.
                rig.Set(names.Mark, true);
                rig.Run(confirm * 0.8f);
                Expect("held for most of the time", 1f, -1f, 0f, 0f);
                rig.Set(names.OnPerson, false);
                rig.Run(0.1f);
                rig.Set(names.OnPerson, true);
                rig.Run(confirm * 0.8f);
                Expect("held again after a break, for most of the time", 1f, -1f, 0f, 0f);
                rig.Run(confirm * 0.2f + 0.5f);
                Expect("held for the whole time", 1f, 1f, 1f, 0f);
                rig.Set(names.Mark, false);
                rig.Run(0.2f);
                Expect("let go", 1f, 1f, 0f, 0f);

                rig.Set(names.Unmark, true);
                rig.Run(confirm + 0.5f);
                Expect("unmark held", 1f, 1f, 0f, 1f);
                rig.Set(names.Unmark, false);
                rig.Set(names.Aim, false);
                rig.Run(0.2f);
                Expect("not aiming", 0f, 0f, 0f, 0f);
            }
        }

        private static void Lamps(List<string> problems)
        {
            var names = new SelectorNames(SelectiveAnimationBuild.Full().Prefix);
            var seen = CircleNames.Seen(SelectiveAnimationBuild.ProbeCircle);
            using (var rig = new Rig(SelectiveAnimationBuild.ProbePrefab, SelectiveAnimationBuild.ProbeController))
            {
                var lamps = SelectiveAnimationBuild.Lamps.ToDictionary(lamp => lamp.Name, lamp => rig.Find(lamp.Name));

                void Expect(string when, params string[] lit)
                {
                    foreach (var lamp in lamps)
                    {
                        var on = lamp.Value.localScale.x > 0.5f;
                        if (on != lit.Contains(lamp.Key))
                            problems.Add("probe, " + when + ": the " + lamp.Key + " lamp is " + (on ? "lit" : "dark"));
                    }
                }

                rig.Set("IsLocal", false);
                rig.Set(SelectiveAnimationBuild.ProbeShown, true);
                rig.Run(0.2f);
                Expect("a viewer nothing is true for", "Control", "Others");

                rig.Set(seen, true);
                rig.Run(0.2f);
                Expect("a viewer who wears a probe", "Control", "Circle", "Others");

                rig.Set(SelectiveAnimationBuild.ProbeDriven, true);
                rig.Set(names.Aim, true);
                rig.Set(names.MeHit, true);
                rig.Set(names.MeRatio, 0.2f);
                rig.Set(names.SightRatio, 1f);
                rig.Run(0.2f);
                Expect("the same viewer, pointed at, where the driver ran", "Control", "Circle", "Driver", "Pointed", "Others");

                rig.Set(names.Mark, true);
                rig.Run(1f);
                rig.Set(names.Mark, false);
                rig.Set(names.MeHit, false);
                rig.Run(1f);
                Expect("the same viewer, marked and left", "Control", "Circle", "Driver", "Selected", "Others");

                rig.Set(SelectiveAnimationBuild.ProbeSynced, true);
                rig.Run(0.2f);
                Expect("the same viewer, the synced lamp on", "Control", "Circle", "Driver", "Selected", "Others", "Synced");
                rig.Set(SelectiveAnimationBuild.ProbeSynced, false);

                rig.Set("IsLocal", true);
                rig.Set(seen, false);
                rig.Set(names.Clear, true);
                rig.Run(1f);
                rig.Set(names.Clear, false);
                rig.Run(1f);
                Expect("the wearer's own client", "Control", "Driver");

                rig.Set(SelectiveAnimationBuild.ProbeShown, false);
                rig.Run(0.2f);
                Expect("the lamps put away");
            }

            // The experiment is the one place anything switches every renderer off, and only for others.
            var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(SelectiveAnimationBuild.ProbeController);
            var strand = controller.layers.FirstOrDefault(layer => layer.name.StartsWith(SelectiveAnimationBuild.ExperimentLayerPrefix, System.StringComparison.Ordinal));
            if (strand == null) problems.Add("probe: no experiment layer that strands the avatar");
            else if (!strand.stateMachine.states.SelectMany(state => state.state.transitions).SelectMany(transition => transition.conditions)
                         .Any(condition => condition.parameter == SelectiveAnimationBuild.ProbeStrand))
                problems.Add("probe: the experiment does not follow " + SelectiveAnimationBuild.ProbeStrand);
        }
    }
}
