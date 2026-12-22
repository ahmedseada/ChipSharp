namespace ChipSharp.Components;

/// <summary>
/// The heading of a magnetic field's horizontal part, for <see cref="Qmc5883l"/> and <see cref="Hmc5883l"/>: the angle
/// from the sensor's X axis toward its Y axis, in whole numbers, with no floating point.
/// </summary>
internal static class CompassHeading
{
    /// <summary>
    /// The angle of (<paramref name="x"/>, <paramref name="y"/>), as atan2(y, x) gives it, in tenths of a degree from 0
    /// to 3599: 0 along +X, 900 along +Y, 1800 along -X, 2700 along -Y; 0 for (0, 0). Within 0.3 of a degree:
    /// the arctangent of the smaller part over the larger, 0 to 45 degrees, is 45 t + 15.64 t (1 - t) degrees (t the
    /// ratio, 0 to 1; the rational approximation in Rajan, Wang, Inkol and Joyal, "Efficient approximations for the
    /// arctangent function", IEEE Signal Processing Magazine, 2006, its largest error 0.22 degrees), rounded to a tenth,
    /// then folded into the right octant. (1200, -900) is 3233 (323.13 degrees). Parts of -32768 to 32767, as the sensors
    /// give them.
    /// </summary>
    public static int Tenths(int x, int y)
    {
        var ax = x < 0 ? -x : x;
        var ay = y < 0 ? -y : y;
        if (ax == 0 && ay == 0)
        {
            return 0;
        }

        var larger = ax > ay ? ax : ay;
        var smaller = ax > ay ? ay : ax;
        var t = ((smaller << 10) + larger / 2) / larger;                   // 0 to 1024 for 0 to 1, rounded
        var angle = (450 * t + ((156 * t * (1024 - t)) >> 10) + 512) >> 10;  // 0 to 450 tenths, rounded
        if (ay > ax)
        {
            angle = 900 - angle;
        }

        if (x < 0)
        {
            angle = 1800 - angle;
        }

        if (y < 0)
        {
            angle = 3600 - angle;
        }

        return angle >= 3600 ? angle - 3600 : angle;
    }
}
