using System;
using System.Collections.Generic;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using Wirenook.Assets.Editor;
using Wirenook.SelectiveAnimation.Core;

namespace Wirenook.SelectiveAnimation.Editor
{
    /// <summary>
    /// A circle: a set of avatars that can each tell, on every viewer's
    /// client, whether that viewer is wearing one of them. It is what lets
    /// spectators see each other and nobody else see them.
    ///
    /// Each member carries two contacts with the circle's tag:
    ///
    ///   Beacon  a sender that is local only, so it exists on its wearer's
    ///           own client and nowhere else
    ///   Watch   a receiver whose parameter is not synced, so every client
    ///           works it out for itself
    ///
    /// On a member's client their own beacon is there, and it touches the
    /// watch of every other member's avatar: <see cref="Seen"/> comes true
    /// on those copies. On the client of someone outside the circle there
    /// is no beacon at all (every member's is on that member's client
    /// only), so nothing comes true. The watch does not answer to its own
    /// avatar, so on the wearer's own client it stays false too; use
    /// <see cref="Members"/> for "the circle, me included".
    ///
    /// A contact reaches three metres at most. Both contacts are therefore
    /// held at the world's origin by a constraint, whatever the avatar does:
    /// every member's beacon and watch are in the same place, at any
    /// distance from each other.
    ///
    /// A circle is a courtesy, not a lock. Its tag is in the uploaded avatar
    /// for anyone who cares to read it, and an avatar built with that tag
    /// is in the circle.
    ///
    /// None of this has run in VRChat. The package's probe has a lamp for
    /// it.
    /// </summary>
    public sealed class Circle
    {
        public const string Package = "Packages/net.wirenook.selective-animation";

        /// <summary>
        /// An empty prefab that is never placed in a scene. A constraint
        /// whose source is outside the scene resolves to the origin, with
        /// no rotation and unit scale: the technique of VRLabs' World
        /// Constraint.
        /// </summary>
        public const string OriginPrefab = Package + "/Prefabs/Support/World Origin.prefab";

        /// <summary>Metres. Both contacts are spheres of this size at one point, so any size touches; small keeps them out of everything else's way.</summary>
        public const float Radius = 0.25f;

        public string Name { get; }

        /// <summary>Bool, each client's own: the person looking carries this circle. False on the wearer's own client.</summary>
        public string Seen => CircleNames.Seen(Name);

        /// <summary>The other members: true on their clients, for their copy of this avatar.</summary>
        public Audience Peers => Audience.WhenTrue(Seen);

        /// <summary>The circle as its members think of it: the other members and the wearer.</summary>
        public Audience Members => Peers.Or(Audience.Wearer);

        /// <summary>Everybody outside the circle.</summary>
        public Audience Outsiders => Members.Not();

        private Circle(string name)
        {
            Name = CircleNames.Checked(name);
        }

        /// <summary>
        /// Creates the world-origin prefab if the package does not have it
        /// yet. Call before editing a prefab that will hold a circle; one
        /// prefab cannot be created while another is open for editing.
        /// </summary>
        public static void Prepare()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefab) == null)
                FeaturePrefab.Edit(OriginPrefab, origin => { });
        }

        /// <summary>
        /// Puts <paramref name="root"/> in a circle. Call it once for each
        /// circle the avatar is in; they share the frame that holds them at
        /// the origin.
        /// </summary>
        public static Circle Configure(GameObject root, string name)
        {
            var circle = new Circle(name);
            var originAsset = AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefab);
            if (originAsset == null)
                throw new InvalidOperationException("Call Circle.Prepare() before building a prefab with a circle.");

            var world = FeaturePrefab.Child(FeaturePrefab.Child(root, "Circles"), "World");
            Follow<VRCParentConstraint>(world, originAsset.transform);
            // Avatar scaling scales everything under the avatar; the world does not scale.
            Follow<VRCScaleConstraint>(world, originAsset.transform);

            var beacon = FeaturePrefab.Ensure<VRCContactSender>(FeaturePrefab.Child(world, circle.Name + " Beacon"));
            beacon.shapeType = ContactBase.ShapeType.Sphere;
            beacon.radius = Radius;
            beacon.localOnly = true;
            beacon.collisionTags = new List<string> { CircleNames.Tag(circle.Name) };

            var watch = FeaturePrefab.Ensure<VRCContactReceiver>(FeaturePrefab.Child(world, circle.Name + " Watch"));
            watch.shapeType = ContactBase.ShapeType.Sphere;
            watch.radius = Radius;
            // Every client runs this one, for its own answer: that is the mechanism.
            watch.localOnly = false;
            watch.allowSelf = false;
            watch.allowOthers = true;
            watch.collisionTags = new List<string> { CircleNames.Tag(circle.Name) };
            watch.receiverType = ContactReceiver.ReceiverType.Constant;
            watch.parameter = circle.Seen;
            return circle;
        }

        private static void Follow<T>(GameObject target, Transform source) where T : VRCConstraintBase
        {
            var constraint = FeaturePrefab.Ensure<T>(target);
            constraint.ClearSources();
            constraint.AddSource(new VRCConstraintSource { SourceTransform = source, Weight = 1f });
            constraint.IsActive = true;
            // Unlocked constraints re-measure their offset instead of moving the object.
            constraint.Locked = true;
            constraint.FreezeToWorld = false;
            constraint.RebakeOffsetsWhenUnfrozen = false;
        }

        /// <summary>The circle's one parameter, for the feature's Modular Avatar declaration: each client's own, never synced.</summary>
        public IEnumerable<ParameterConfig> Parameters()
        {
            yield return new ParameterConfig { nameOrPrefix = Seen, syncType = ParameterSyncType.NotSynced, localOnly = true };
        }
    }
}
