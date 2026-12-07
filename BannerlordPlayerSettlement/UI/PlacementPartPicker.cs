using System;
using System.Collections.Generic;
using System.Linq;

using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace BannerlordPlayerSettlement.UI
{
    internal sealed class PlacementPartPicker
    {
        private int[] _hits = Array.Empty<int>();
        private Vec2 _position;
        private int _selected;

        internal void Reset() => _hits = Array.Empty<int>();

        internal int? Pick(int[] hits, Vec2 position)
        {
            if (hits.Length == 0)
            {
                Reset();
                return null;
            }

            bool repeat = _position.DistanceSquared(position) <= 16f && _hits.SequenceEqual(hits);
            _selected = repeat ? (_selected + 1) % hits.Length : 0;
            _position = position;
            _hits = hits;
            return hits[_selected];
        }

        internal static int[] FindHits(GameEntity root, IReadOnlyList<GameEntity> children, Vec3 start, Vec3 end)
        {
            var ray = end - start;
            float length = ray.Length;
            if (!MBMath.IsValidValue(length) || length <= 0f)
                return Array.Empty<int>();

            var direction = ray / length;
            var hits = new List<(int Index, float Distance)>();
            for (int index = -1; index < children.Count; index++)
            {
                var part = index < 0 ? root : children[index];
                if (!part.IsVisibleIncludeParents() || part.MultiMeshComponentCount == 0 ||
                    (part.EntityVisibilityFlags & (EntityVisibilityFlags.VisibleOnlyWhenEditing | EntityVisibilityFlags.VisibleOnlyForEnvmap)) != 0)
                    continue;

                part.ValidateBoundingBox();
                var bounds = part.GetLocalBoundingBox();
                float? fraction = IntersectBounds(start, end, part.GetGlobalFrame(), bounds.min, bounds.max);
                if (!fraction.HasValue)
                    continue;

                // Render-only parts can lack a collision surface. Use their oriented bounds for those hits.
                float distance = length;
                if (!part.RayHitEntity(start, direction, length, ref distance) || !(distance >= 0f && distance <= length))
                    distance = fraction.Value * length;

                hits.Add((index, distance));
            }

            return OrderHits(hits);
        }

        internal static int[] OrderHits(List<(int Index, float Distance)> hits) => hits
            .OrderBy(hit => hit.Distance).ThenBy(hit => hit.Index < 0 ? int.MaxValue : hit.Index)
            .Select(hit => hit.Index).ToArray();

        internal static float? IntersectBounds(Vec3 start, Vec3 end, MatrixFrame frame, Vec3 min, Vec3 max)
        {
            var localStart = frame.TransformToLocalNonOrthogonal(start);
            var delta = frame.TransformToLocalNonOrthogonal(end) - localStart;
            if (!localStart.IsValid || !delta.IsValid || !min.IsValid || !max.IsValid)
                return null;

            float enter = 0f;
            float exit = 1f;
            for (int axis = 0; axis < 3; axis++)
            {
                if (min[axis] > max[axis])
                    return null;

                if (Math.Abs(delta[axis]) < 0.000001f)
                {
                    if (localStart[axis] < min[axis] || localStart[axis] > max[axis])
                        return null;
                    continue;
                }

                float near = (min[axis] - localStart[axis]) / delta[axis];
                float far = (max[axis] - localStart[axis]) / delta[axis];
                enter = Math.Max(enter, Math.Min(near, far));
                exit = Math.Min(exit, Math.Max(near, far));
                if (enter > exit)
                    return null;
            }

            return enter;
        }
    }
}
