using System;

using TaleWorlds.Library;

namespace BannerlordPlayerSettlement.UI
{
    internal enum PlacementMouseGesture { None, Rotate, Tilt, Scale, Height }

    internal static class PlacementMouseControls
    {
        internal static PlacementMouseGesture GetGesture(bool alt, bool control, bool shift) => (alt, control, shift) switch
        {
            (true, false, false) => PlacementMouseGesture.Rotate,
            (false, true, false) => PlacementMouseGesture.Tilt,
            (false, false, true) => PlacementMouseGesture.Scale,
            (false, true, true) => PlacementMouseGesture.Height,
            _ => PlacementMouseGesture.None
        };

        internal static bool Apply(PlacementMouseGesture gesture, ref MatrixFrame frame, float dx, float dy,
            float mouseSensitivity, float rotationSpeed)
        {
            // Bound one frame's movement so a focus change can't throw the preview out of place.
            dx = MBMath.ClampFloat(dx, -120f, 120f);
            dy = MBMath.ClampFloat(dy, -120f, 120f);
            float rotationFactor = 0.002f * mouseSensitivity * rotationSpeed;

            switch (gesture)
            {
                case PlacementMouseGesture.Rotate when dx != 0f:
                    frame.rotation.RotateAboutUp(-dx * rotationFactor);
                    return true;
                case PlacementMouseGesture.Tilt when dx != 0f || dy != 0f:
                    frame.rotation.RotateAboutForward(-dx * rotationFactor);
                    frame.rotation.RotateAboutSide(-dy * rotationFactor);
                    return true;
                case PlacementMouseGesture.Scale when dy != 0f:
                {
                    var scale = frame.GetScale();
                    float size = Math.Max(scale.x, Math.Max(scale.y, scale.z));
                    if (size <= 0f)
                        return false;

                    // Allow oversized or undersized prefab parts to move back toward the usual range.
                    float minimum = Math.Min(size, 0.02f);
                    float maximum = Math.Max(size, 20f);
                    float target = MBMath.ClampFloat(size * (float)Math.Exp(-dy * 0.006f), minimum, maximum);
                    float factor = target / size;
                    frame.Scale(new Vec3(factor, factor, factor));
                    return factor != 1f;
                }
                case PlacementMouseGesture.Height when dy != 0f:
                    frame.origin.z -= dy * 0.015f;
                    return true;
                default:
                    return false;
            }
        }
    }
}

