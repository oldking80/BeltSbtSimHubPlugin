using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace BeltSbtSimHubPlugin
{
    public enum AutoMaxGBehavior { Continuous = 0, StablePerCar = 1 }

    // Settings model for the MAIRA SBT SimHub plugin.
    // Serialised to/from JSON by SimHub via ReadCommonSettings / SaveCommonSettings.
    // All defaults and valid ranges mirror the MAIRA SeatBeltTensioner settings.
    public class SbtPluginSettings : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        // -----------------------------------------------------------------------
        // Connection
        // -----------------------------------------------------------------------

        // Master on/off switch for the entire plugin.
        public bool SbtEnabled { get; set; } = true;

        // Attempt to locate and connect to the SBT device automatically at startup.
        public bool AutoConnect { get; set; } = true;

        // Windows audio feedback for encoder selection and rotation, saved per user profile.
        public bool EncoderAudioFeedbackEnabled { get; set; } = true;

        // Keep replay telemetry disabled unless the user explicitly opts in.
        private volatile bool _useReplayTelemetry = false;
        public bool UseReplayTelemetry
        {
            get => _useReplayTelemetry;
            set => _useReplayTelemetry = value;
        }

        // -----------------------------------------------------------------------
        // Calibration angles  (degrees → converted to tenths for serial commands)
        //
        //   Minimum : default 60°,  valid range 0–90°
        //   Neutral : default 90°,  clamped between Minimum and Maximum
        //   Maximum : default 120°, valid range 90–180°
        // -----------------------------------------------------------------------

        private float _minimumAngle = 60f;
        private float _neutralAngle = 90f;
        private float _maximumAngle = 120f;
        private float _maxMotorSpeed = 180f;

        public float MinimumAngle { get => _minimumAngle; set => Set(ref _minimumAngle, value); }
        public float NeutralAngle { get => _neutralAngle; set => Set(ref _neutralAngle, value); }
        public float MaximumAngle { get => _maximumAngle; set => Set(ref _maximumAngle, value); }

        // Maximum motor speed in degrees per second.
        // Sent to firmware as tenths of a degree per second (value * 10), clamped to [50, 2400].
        // Default 180 deg/s; valid range 5–240 deg/s.  Matches MAIRA's SeatBeltTensionerMaxMotorSpeed.
        public float MaxMotorSpeed { get => _maxMotorSpeed; set => Set(ref _maxMotorSpeed, value); }

        // When true the two arms are physically swapped; sends IL0001R0001 on connect.
        public bool InvertedArms { get; set; } = false;

        // Swap the left/right position commands in software, without changing rotation direction.
        public bool SwapLeftRightServos { get; set; } = false;

        // -----------------------------------------------------------------------
        // Axis scaling: G value that maps to normalised output = ±1.
        //   Default 10 G each;  valid range 0.1–50 G.
        // -----------------------------------------------------------------------

        public float SurgeMaxG { get; set; } = 10f;
        public float SwayMaxG  { get; set; } = 10f;
        public float HeaveMaxG { get; set; } = 10f;

        // Learn the three Max G limits from observed telemetry for the active AMS2 class.
        public bool AutoMaxG { get; set; } = false;
        // Existing profiles keep the original continuous behavior unless changed in the UI.
        public AutoMaxGBehavior AutoMaxGBehavior { get; set; } = AutoMaxGBehavior.Continuous;
        // Stable automatic values are separate from the category/class overrides.
        public List<CarMaxGValues> LearnedCars { get; set; } = new List<CarMaxGValues>();

        // -----------------------------------------------------------------------
        // Axis enable / disable
        // -----------------------------------------------------------------------

        public bool SurgeEnabled { get; set; } = true;
        public bool SwayEnabled  { get; set; } = true;
        public bool HeaveEnabled { get; set; } = true;

        // -----------------------------------------------------------------------
        // Axis inversion
        // Heave defaults to inverted (mirrors MAIRA's AxisMode.Inverted default).
        // -----------------------------------------------------------------------

        public bool SurgeInvert { get; set; } = false;
        public bool SwayInvert  { get; set; } = false;
        public bool HeaveInvert { get; set; } = true;

        // When true, negative sway values (the loosening side) are clamped to zero so
        // only the tightening belt reacts; the opposite belt stays at neutral.
        public bool SwayTightenOnly { get; set; } = false;

        // -----------------------------------------------------------------------
        // Dead zone per axis  [0, 0.5]
        // -----------------------------------------------------------------------

        private float _surgeDeadZone;
        private float _swayDeadZone;
        private float _heaveDeadZone;
        public float SurgeDeadZone { get => _surgeDeadZone; set => Set(ref _surgeDeadZone, value); }
        public float SwayDeadZone  { get => _swayDeadZone;  set => Set(ref _swayDeadZone, value); }
        public float HeaveDeadZone { get => _heaveDeadZone; set => Set(ref _heaveDeadZone, value); }

        // -----------------------------------------------------------------------
        // Curve per axis  [-1, 1]; 0 = linear
        // -----------------------------------------------------------------------

        private float _surgeCurve;
        private float _swayCurve;
        private float _heaveCurve;
        public float SurgeCurve { get => _surgeCurve; set => Set(ref _surgeCurve, value); }
        public float SwayCurve  { get => _swayCurve;  set => Set(ref _swayCurve, value); }
        public float HeaveCurve { get => _heaveCurve; set => Set(ref _heaveCurve, value); }

        // -----------------------------------------------------------------------
        // Smoothing per axis  [0, 0.95]; 0 = no smoothing (EMA alpha = 1)
        // -----------------------------------------------------------------------

        private float _surgeSmoothing;
        private float _swaySmoothing;
        private float _heaveSmoothing;
        public float SurgeSmoothing { get => _surgeSmoothing; set => Set(ref _surgeSmoothing, value); }
        public float SwaySmoothing  { get => _swaySmoothing;  set => Set(ref _swaySmoothing, value); }
        public float HeaveSmoothing { get => _heaveSmoothing; set => Set(ref _heaveSmoothing, value); }

        // -----------------------------------------------------------------------
        // ABS vibration effect
        //
        // When ABSActive is non-zero the firmware is sent an EL/R vibration
        // command at the configured frequency (Hz) and amplitude (degrees).
        // -----------------------------------------------------------------------

        public bool  AbsEffectEnabled   { get; set; } = true;
        public float AbsFrequency       { get; set; } = 10f;   // Hz; range 1–15
        public float AbsAmplitude       { get; set; } = 30f;   // degrees; range 0–60

        // Independent front-wheel lock vibration. Off by default for existing profiles.
        // SimHub's FeedbackData supplies separate front-left/front-right lock values.
        public bool FrontLockEffectEnabled { get; set; } = false;
        public float FrontLockFrequency { get; set; } = 8f;   // Hz; range 1-15
        public float FrontLockAmplitude { get; set; } = 25f;  // degrees; range 0-60

        // Profile values are nullable: null means inherit from the parent.
        // The original axis limits above remain the default profile.
        public List<ProfileOverride> Profiles { get; set; } = new List<ProfileOverride>();
        public string ManualCategory { get; set; } = "";

        public SbtPluginSettings Copy()
        {
            var copy = (SbtPluginSettings)MemberwiseClone();
            copy.PropertyChanged = null;
            copy.Profiles = Profiles?.Select(p => p.Copy()).ToList() ?? new List<ProfileOverride>();
            copy.LearnedCars = LearnedCars?.Select(p => p.Copy()).ToList() ?? new List<CarMaxGValues>();
            return copy;
        }
    }

    public class CarMaxGValues
    {
        public string Key { get; set; } = "";
        public string Model { get; set; } = "";
        public float SurgeMaxG { get; set; }
        public float SwayMaxG { get; set; }
        public float HeaveMaxG { get; set; }

        public CarMaxGValues Copy() => (CarMaxGValues)MemberwiseClone();
    }

    public class ProfileOverride
    {
        public string Category { get; set; }
        public string ClassKey { get; set; } = "";
        public float? SurgeMaxG { get; set; }
        public float? SwayMaxG { get; set; }
        public float? HeaveMaxG { get; set; }

        public ProfileOverride Copy() => (ProfileOverride)MemberwiseClone();
    }

    public class SbtUserProfile
    {
        public string Name { get; set; }
        public SbtPluginSettings Settings { get; set; } = new SbtPluginSettings();
    }

    public class SbtUserProfileStore
    {
        public string ActiveName { get; set; } = "Predefinito";
        public List<SbtUserProfile> Items { get; set; } = new List<SbtUserProfile>();

        public SbtUserProfileStore Copy() => new SbtUserProfileStore
        {
            ActiveName = ActiveName,
            Items = Items.Select(p => new SbtUserProfile
            {
                Name = p.Name,
                Settings = p.Settings?.Copy() ?? new SbtPluginSettings()
            }).ToList()
        };
    }
}

