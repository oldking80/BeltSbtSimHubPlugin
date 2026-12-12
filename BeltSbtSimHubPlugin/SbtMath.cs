using System;

namespace BeltSbtSimHubPlugin
{
    // Math helpers ported from MAIRA's MathZ class.
    // Only the portions needed by the SBT plugin are included here.
    //
    // NOTE: MathF is not available in .NET Framework 4.8.
    //       All float math is performed by casting System.Math results.
    internal static class SbtMath
    {
        // Standard gravity constant (m/s²).
        public const float OneG = 9.80665f;

        // Degrees to radians conversion factor.
        public const float DegreesToRadians = (float)(Math.PI / 180.0);

        // -----------------------------------------------------------------------
        // SoftLimiter
        //
        // Ported directly from MathZ.SoftLimiter in the MAIRA source.
        //
        // Values inside [-Threshold, +Threshold] pass through unchanged.
        // Values beyond that region are progressively compressed by a
        // sine-eased knee so the output approaches ±1 smoothly instead of
        // hard-clipping.  The result can very slightly exceed ±1 for very
        // large inputs, but it never grows without bound.
        // -----------------------------------------------------------------------

        private const  float SoftLimiterWidth = 1.13333f;

        // These are computed once at class-load time because Math.PI is double
        // and MathF.PI is unavailable on .NET Framework 4.8.
        private static readonly float _softLimiterHalfWidth;
        private static readonly float _softLimiterThreshold;
        private static readonly float _softLimiterWidthOverPi;

        static SbtMath()
        {
            _softLimiterHalfWidth  = SoftLimiterWidth * 0.5f;
            _softLimiterWidthOverPi = SoftLimiterWidth / (float)Math.PI;

            // Threshold = 1 - 0.5 * (halfWidth - width / PI)
            _softLimiterThreshold  = 1f - 0.5f * (_softLimiterHalfWidth - _softLimiterWidthOverPi);
        }

        public static float SoftLimiter(float value)
        {
            float absValue = Math.Abs(value);

            if (absValue <= _softLimiterThreshold)
                return value;

            // Sine-eased compression knee (mirrors MAIRA exactly).
            float sinArg = (float)Math.PI * (absValue - _softLimiterThreshold + _softLimiterHalfWidth) / SoftLimiterWidth;

            float magnitude = 1f
                + 0.5f * (absValue - _softLimiterThreshold - _softLimiterHalfWidth)
                + 0.5f * _softLimiterWidthOverPi * (float)Math.Sin(sinArg);

            return (float)Math.Sign(value) * magnitude;
        }

        // -----------------------------------------------------------------------
        // Saturate — clamp to [0, 1].
        // -----------------------------------------------------------------------
        public static float Saturate(float value)
            => value < 0f ? 0f : (value > 1f ? 1f : value);

        // -----------------------------------------------------------------------
        // InverseLerp — returns the fraction t in [0, 1] such that Lerp(start, end, t) == value.
        // Ported from MathZ.InverseLerp.
        // -----------------------------------------------------------------------
        public static float InverseLerp(float start, float end, float value)
        {
            float d = end - start;

            if (Math.Abs(d) < 1e-6f)
                return value < start ? 0f : 1f;

            return Saturate((value - start) / d);
        }

        // -----------------------------------------------------------------------
        // Smoothstep — smooth Hermite interpolation from 0 to 1 over [start, end].
        // Ported from MathZ.Smoothstep.
        // -----------------------------------------------------------------------
        public static float Smoothstep(float start, float end, float value)
        {
            float t = Saturate((value - start) / (end - start));
            return t * t * (3f - 2f * t);
        }

        // -----------------------------------------------------------------------
        // CurveToPower — maps a curve setting [-1, 1] to a power exponent.
        // curve == 0 → power == 1 (linear).
        // Ported from MathZ.CurveToPower.
        // -----------------------------------------------------------------------
        public static float CurveToPower(float curve)
        {
            return curve >= 0f
                ? 1f + curve * 4f
                : 1f + curve * 0.75f;
        }

        // -----------------------------------------------------------------------
        // ApplyDeadZone — zeros values within [-deadZone, +deadZone] and rescales
        // the remainder to restore the full [-1, 1] output range.
        // Ported from SeatBeltTensioner.ApplyDeadZone.
        // -----------------------------------------------------------------------
        public static float ApplyDeadZone(float value, float deadZone)
        {
            if (deadZone <= 0f)
                return value;

            float absValue = Math.Abs(value);

            if (absValue <= deadZone)
                return 0f;

            float rescaled = (absValue - deadZone) / (1f - deadZone);
            return value < 0f ? -rescaled : rescaled;
        }

        // -----------------------------------------------------------------------
        // ApplyCurve — applies a power-curve to a normalised value while
        // preserving its sign.  curve == 0 → no change.
        // Ported from SeatBeltTensioner.ApplyCurve.
        // -----------------------------------------------------------------------
        public static float ApplyCurve(float value, float curve)
        {
            if (curve == 0f)
                return value;

            float power = CurveToPower(curve);
            float absResult = (float)Math.Pow(Math.Abs(value), power);
            return value < 0f ? -absResult : absResult;
        }

        // -----------------------------------------------------------------------
        // ApplySmoothing — exponential moving average.
        // smoothed is updated in place; returns the new smoothed value.
        // Ported from SeatBeltTensioner.ApplySmoothing.
        // -----------------------------------------------------------------------
        public static float ApplySmoothing(float value, ref float smoothed, float smoothing)
        {
            if (smoothing <= 0f)
            {
                smoothed = value;
                return value;
            }

            float alpha = 1f - smoothing;
            smoothed += alpha * (value - smoothed);
            return smoothed;
        }
    }
}

