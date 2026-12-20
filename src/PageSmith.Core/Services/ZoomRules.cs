namespace PageSmith.Core.Services;

public static class ZoomRules
{
    public const double Minimum = 0.25;
    public const double Maximum = 4.0;
    public const double WheelStep = 0.1;

    public static double Change(double current, int wheelDelta)
    {
        if (wheelDelta == 0)
        {
            return Math.Clamp(current, Minimum, Maximum);
        }

        var step = wheelDelta > 0 ? WheelStep : -WheelStep;
        return Math.Clamp(
            Math.Round((current + step) * 100) / 100,
            Minimum,
            Maximum);
    }
}
