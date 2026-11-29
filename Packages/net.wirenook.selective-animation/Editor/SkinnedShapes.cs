using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Wirenook.Assets;
using Wirenook.Assets.Editor;

namespace Wirenook.SelectiveAnimation.Editor
{
    /// <summary>
    /// A handful of flat-coloured shapes, each carried by one bone, as one
    /// skinned mesh made in code: the reticle's rings and the probe's lamps.
    /// There is nothing here worth opening a modelling program for.
    ///
    /// Skinned, and wearing the shared <c>wirenook</c> material with
    /// colours from its palette, so that an avatar build can join the lot
    /// to the avatar's own mesh: it then costs no mesh and no material slot.
    /// Each shape is shown and hidden by scaling its bone, as every wirenook
    /// prop is.
    /// </summary>
    public sealed class SkinnedShapes
    {
        private readonly ShapePaint _paint;

        /// <param name="paint">What the shapes wear; the shared wirenook material when left out.</param>
        public SkinnedShapes(ShapePaint paint = null)
        {
            _paint = paint ?? new ShapePaint();
        }

        private readonly List<Transform> _bones = new List<Transform>();
        private readonly List<Vector3> _positions = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private readonly List<Vector2> _colours = new List<Vector2>();
        private readonly List<int> _owners = new List<int>();
        private readonly List<int> _triangles = new List<int>();

        private int Bone(Transform bone)
        {
            var index = _bones.IndexOf(bone);
            if (index >= 0) return index;
            _bones.Add(bone);
            return _bones.Count - 1;
        }

        private int Vertex(int bone, Vector2 colour, Vector3 position, Vector3 normal)
        {
            _positions.Add(position);
            _normals.Add(normal.normalized);
            _colours.Add(colour);
            _owners.Add(bone);
            return _positions.Count - 1;
        }

        /// <summary>A triangle that faces the way its first corner's normal points.</summary>
        private void Triangle(int a, int b, int c)
        {
            var facing = Vector3.Cross(_positions[b] - _positions[a], _positions[c] - _positions[a]);
            // Unity's front faces are wound clockwise: the cross product of
            // the first two edges points at whoever can see them.
            if (Vector3.Dot(facing, _normals[a]) < 0f) (b, c) = (c, b);
            _triangles.Add(a);
            _triangles.Add(b);
            _triangles.Add(c);
        }

        /// <summary>
        /// Part of a flat ring in the bone's XY plane, seen from both sides.
        /// A whole turn is a ring; with <paramref name="inner"/> at nought, a disc.
        /// </summary>
        /// <param name="swatch">A colour of the wirenook palette, by name.</param>
        /// <param name="fromDegrees">Where the arc starts, anticlockwise from +X.</param>
        public SkinnedShapes Arc(Transform bone, string swatch, float inner, float outer,
            float fromDegrees = 0f, float sweepDegrees = 360f, int segments = 24)
        {
            var owner = Bone(bone);
            var colour = _paint.Colour(swatch);
            foreach (var facing in new[] { Vector3.forward, Vector3.back })
            {
                var first = _positions.Count;
                for (var step = 0; step <= segments; step++)
                {
                    var angle = (fromDegrees + sweepDegrees * step / segments) * Mathf.Deg2Rad;
                    var around = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                    Vertex(owner, colour, around * inner, facing);
                    Vertex(owner, colour, around * outer, facing);
                }

                for (var step = 0; step < segments; step++)
                {
                    var at = first + step * 2;
                    Triangle(at, at + 1, at + 3);
                    if (inner > 0f) Triangle(at, at + 3, at + 2);
                }
            }

            return this;
        }

        /// <summary>A straight bar in the bone's XY plane, from one point to another, seen from both sides.</summary>
        public SkinnedShapes Bar(Transform bone, string swatch, Vector2 from, Vector2 to, float width)
        {
            var owner = Bone(bone);
            var colour = _paint.Colour(swatch);
            var along = (to - from).normalized;
            var side = new Vector2(-along.y, along.x) * (width * 0.5f);
            var corners = new[] { from + side, from - side, to - side, to + side };
            foreach (var facing in new[] { Vector3.forward, Vector3.back })
            {
                var first = _positions.Count;
                foreach (var corner in corners) Vertex(owner, colour, new Vector3(corner.x, corner.y, 0f), facing);
                Triangle(first, first + 1, first + 2);
                Triangle(first, first + 2, first + 3);
            }

            return this;
        }

        /// <summary>A faceted ball about the bone.</summary>
        public SkinnedShapes Ball(Transform bone, string swatch, float radius, int rings = 5, int segments = 8)
        {
            var owner = Bone(bone);
            var colour = _paint.Colour(swatch);
            var first = _positions.Count;
            for (var ring = 0; ring <= rings; ring++)
            {
                var polar = Mathf.PI * ring / rings;
                for (var segment = 0; segment <= segments; segment++)
                {
                    var around = 2f * Mathf.PI * segment / segments;
                    var normal = new Vector3(Mathf.Sin(polar) * Mathf.Cos(around), Mathf.Cos(polar), Mathf.Sin(polar) * Mathf.Sin(around));
                    Vertex(owner, colour, normal * radius, normal);
                }
            }

            for (var ring = 0; ring < rings; ring++)
            {
                for (var segment = 0; segment < segments; segment++)
                {
                    var at = first + ring * (segments + 1) + segment;
                    var below = at + segments + 1;
                    // The caps come to a point: one of each pair of triangles there has no area.
                    if (ring > 0) Triangle(below, at, at + 1);
                    if (ring < rings - 1) Triangle(below, at + 1, below + 1);
                }
            }

            return this;
        }

        /// <summary>
        /// Writes the mesh and puts it on a renderer named
        /// <paramref name="name"/> directly under <paramref name="root"/>.
        /// The bones must be where they rest when this is called: that pose
        /// is the one the mesh is bound in.
        /// </summary>
        public SkinnedMeshRenderer Build(GameObject root, string name, string meshPath)
        {
            if (_bones.Count == 0) throw new InvalidOperationException("No shapes were added.");
            var material = _paint.Material != null
                ? _paint.Material
                : AssetDatabase.LoadAssetAtPath<Material>(WirenookMaterials.PathFor(WirenookMaterials.Solid));
            if (material == null)
                throw new FileNotFoundException("The shared wirenook material is missing; run Tools > Wirenook > Assets > Rebuild Materials.",
                    WirenookMaterials.PathFor(WirenookMaterials.Solid));

            var holder = FeaturePrefab.Child(root, name);
            var toMesh = holder.transform.worldToLocalMatrix;
            var positions = new Vector3[_positions.Count];
            var normals = new Vector3[_positions.Count];
            var weights = new BoneWeight[_positions.Count];
            for (var vertex = 0; vertex < positions.Length; vertex++)
            {
                var place = toMesh * _bones[_owners[vertex]].localToWorldMatrix;
                positions[vertex] = place.MultiplyPoint3x4(_positions[vertex]);
                normals[vertex] = place.MultiplyVector(_normals[vertex]).normalized;
                weights[vertex] = new BoneWeight { boneIndex0 = _owners[vertex], weight0 = 1f };
            }

            var binds = new Matrix4x4[_bones.Count];
            for (var bone = 0; bone < binds.Length; bone++)
                binds[bone] = _bones[bone].worldToLocalMatrix * holder.transform.localToWorldMatrix;

            var mesh = AssetFolders.LoadOrCreate(meshPath, () => new Mesh());
            mesh.Clear();
            // An asset's main object goes by its file's name.
            mesh.name = Path.GetFileNameWithoutExtension(meshPath);
            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.SetUVs(0, _colours);
            mesh.boneWeights = weights;
            mesh.bindposes = binds;
            mesh.SetTriangles(_triangles, 0);
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);

            var renderer = FeaturePrefab.Ensure<SkinnedMeshRenderer>(holder);
            renderer.sharedMesh = mesh;
            renderer.bones = _bones.ToArray();
            renderer.rootBone = holder.transform;
            renderer.sharedMaterials = new[] { material };
            // On its own (before a build joins it to the avatar) it is drawn
            // wherever its bones have gone, not where they rested.
            renderer.updateWhenOffscreen = true;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            var marker = holder.GetComponent<WirenookPcOnly>();
            if (_paint.PcOnly && marker == null) holder.AddComponent<WirenookPcOnly>();
            if (!_paint.PcOnly && marker != null) UnityEngine.Object.DestroyImmediate(marker);
            return renderer;
        }
    }

    /// <summary>
    /// What a set of shapes is drawn with. Left as it is, that is the shared
    /// <c>wirenook</c> material and its palette, which costs nothing on an
    /// avatar that already wears it (any wirenook prop brings it) and one
    /// material slot on an avatar that does not.
    ///
    /// An avatar with a material of its own to spare a few texels of can
    /// have the shapes drawn with that instead: give the material, and
    /// where on it each colour the shapes ask for is. Joined to the
    /// avatar's mesh they then cost no slot anywhere.
    /// </summary>
    public sealed class ShapePaint
    {
        /// <summary>The material; null for the shared wirenook one.</summary>
        public Material Material;

        /// <summary>
        /// Where on the material's main texture a colour is, by the name
        /// the shapes use for it (a swatch of the wirenook palette: the
        /// reticle asks for <c>glow-white</c>, <c>glow-cyan</c>,
        /// <c>glow-green</c> and <c>glow-orange</c>). Null for the
        /// wirenook palette itself.
        /// </summary>
        public Func<string, Vector2> Uv;

        /// <summary>
        /// Leave the shapes out of Android and iOS builds, where a material
        /// slot is a third or a half of all an avatar may have.
        /// </summary>
        public bool PcOnly;

        public Vector2 Colour(string swatch) => Uv != null ? Uv(swatch) : WirenookPalette.Uv(swatch);
    }
}
