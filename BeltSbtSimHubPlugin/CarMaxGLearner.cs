using System;

namespace BeltSbtSimHubPlugin
{
    // Learns once from sustained driving, then hands a fixed value to the active user profile.
    // The continuous class learner in BeltSbtPlugin is intentionally independent.
    internal sealed class CarMaxGLearner
    {
        internal const int WindowSize = 1200;
        private const float MaximumSampleG = 8f;
        private const float SuddenJumpG = 2.5f;
        private readonly float[] _surge = new float[WindowSize];
        private readonly float[] _sway = new float[WindowSize];
        private readonly float[] _heave = new float[WindowSize];
        private int _next;
        private int _count;
        private int _accepted;
        private int _cooldown;
        private int _stableChecks;
        private bool _hasPrevious;
        private float _previousSurge, _previousSway, _previousHeave;
        private float _candidateSurge, _candidateSway, _candidateHeave;

        internal string Key { get; private set; } = "";
        internal int AcceptedSamples => _accepted;
        internal string Status { get; private set; } = "In attesa della vettura";

        internal void Reset(string key)
        {
            Key = key ?? "";
            _next = _count = _accepted = _cooldown = _stableChecks = 0;
            _hasPrevious = false;
            _candidateSurge = _candidateSway = _candidateHeave = 0f;
            Status = string.IsNullOrEmpty(Key) ? "In attesa della vettura" : "Raccolta dati di guida";
        }

        internal bool Add(float surge, float sway, float heave, float speedKmh,
            out float surgeLimit, out float swayLimit, out float heaveLimit)
        {
            surgeLimit = swayLimit = heaveLimit = 0f;
            if (string.IsNullOrEmpty(Key) || speedKmh < 30f ||
                !Valid(surge) || !Valid(sway) || !Valid(heave)) return false;

            if (_cooldown > 0) { _cooldown--; return false; }
            if (_hasPrevious && (Math.Abs(surge - _previousSurge) > SuddenJumpG ||
                Math.Abs(sway - _previousSway) > SuddenJumpG ||
                Math.Abs(heave - _previousHeave) > SuddenJumpG))
            {
                // Exclude a collision-sized discontinuity and its short aftermath.
                _cooldown = 20;
                return false;
            }

            _previousSurge = surge; _previousSway = sway; _previousHeave = heave;
            _hasPrevious = true;
            _surge[_next] = surge; _sway[_next] = sway; _heave[_next] = heave;
            _next = (_next + 1) % WindowSize;
            _count = Math.Min(_count + 1, WindowSize);
            _accepted++;
            if (_accepted < WindowSize || (_accepted - WindowSize) % 100 != 0) return false;

            Range(_surge, _count, out float surgeLow, out float surgeHigh);
            Range(_sway, _count, out float swayLow, out float swayHigh);
            Range(_heave, _count, out float heaveLow, out float heaveHigh);
            if (surgeHigh - surgeLow < 0.30f || swayHigh - swayLow < 0.30f ||
                heaveHigh - heaveLow < 0.25f)
            {
                _stableChecks = 0;
                Status = "Serve più variazione di accelerazione sui tre assi";
                return false;
            }

            surgeLimit = Limit(surgeLow, surgeHigh, 0.5f);
            swayLimit = Limit(swayLow, swayHigh, 0.5f);
            heaveLimit = Limit(heaveLow, heaveHigh, 1.5f);
            bool stable = _stableChecks > 0 && Near(_candidateSurge, surgeLimit) &&
                Near(_candidateSway, swayLimit) && Near(_candidateHeave, heaveLimit);
            _stableChecks = stable ? _stableChecks + 1 : 1;
            _candidateSurge = surgeLimit;
            _candidateSway = swayLimit;
            _candidateHeave = heaveLimit;
            Status = "Verifica stabilità: " + _stableChecks + "/3";
            return _stableChecks >= 3;
        }

        private static bool Valid(float value) => !float.IsNaN(value) &&
            !float.IsInfinity(value) && Math.Abs(value) <= MaximumSampleG;

        private static float Limit(float low, float high, float floor) =>
            Math.Max(floor, Math.Min(50f, 1.2f * Math.Max(Math.Abs(low), Math.Abs(high))));

        private static bool Near(float a, float b) =>
            Math.Abs(a - b) <= Math.Max(0.10f, 0.08f * a);

        private static void Range(float[] samples, int count, out float low, out float high)
        {
            var sorted = new float[count];
            Array.Copy(samples, sorted, count);
            Array.Sort(sorted);
            low = sorted[(int)Math.Floor((count - 1) * 0.05)];
            high = sorted[(int)Math.Ceiling((count - 1) * 0.95)];
        }
    }
}
