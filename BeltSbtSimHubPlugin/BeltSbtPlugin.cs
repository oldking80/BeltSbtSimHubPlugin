using GameReaderCommon;
using SimHub.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace BeltSbtSimHubPlugin
{
    internal enum CalibrationParameter { None, Minimum, Neutral, Maximum }
    internal enum VibrationTestMode { None, Both, Left, Right }

    [PluginDescription("Drives the MAIRA Seat Belt Tensioner hardware over USB serial using SimHub telemetry. No MAIRA app required.")]
    [PluginAuthor("MAIRA")]
    [PluginName("Cinghie SBT")]
    public class BeltSbtPlugin : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        public PluginManager PluginManager { get; set; }
        public ImageSource PictureIcon => null;
        public string LeftMenuTitle => "Cinghie SBT";

        public SbtPluginSettings Settings { get; private set; }
        private readonly object _userProfileLock = new object();
        private SbtUserProfileStore _userProfileStore;
        public string ActiveUserProfileName { get { lock (_userProfileLock) return _userProfileStore.ActiveName; } }
        public IReadOnlyList<string> UserProfileNames
        {
            get { lock (_userProfileLock) return _userProfileStore.Items.Select(p => p.Name).ToList(); }
        }
        public bool IsConnected => _isConnected && _serial.IsOpen;
        public bool AutoReconnectPaused { get { lock (_connectionLock) return _autoReconnectPaused; } }
        public string PortName => _serial.PortName;
        public string ConnectionError => _serial.LastError;
        public bool IsOnTrack => _isOnTrack;
        public float LiveSurgeG { get; private set; }
        public float LiveSwayG { get; private set; }
        public float LiveHeaveG { get; private set; }
        public float LiveFrontLeftLock { get; private set; }
        public float LiveFrontRightLock { get; private set; }
        public bool FrontLockDataAvailable { get; private set; }
        public bool LiveAbsActive { get; private set; }
        public float LiveBrake { get; private set; }
        public float LiveSpeedKmh { get; private set; }
        public int AbsActivationCount { get; private set; }
        public int FrontLockActivationCount { get; private set; }
        public string VibrationCommandStatus => _vibrationCommandStatus;
        private volatile string _vibrationCommandStatus = "Vibrazione non richiesta";
        private bool _previousAbsActive;
        private bool _previousFrontLockActive;
        public float LiveLeftDegrees { get; private set; }
        public float LiveRightDegrees { get; private set; }
        public ResolvedProfile ActiveProfile { get; private set; }
        private readonly object _profileLock = new object();
        private volatile string _activeCarModel = "";
        private volatile string _activeCarKey = "";
        public string ActiveCarModel => _activeCarModel;
        public bool HasActiveCarIdentity => !string.IsNullOrEmpty(_activeCarKey);
        public float EffectiveSurgeMaxG { get; private set; } = 10f;
        public float EffectiveSwayMaxG { get; private set; } = 10f;
        public float EffectiveHeaveMaxG { get; private set; } = 10f;
        private enum EncoderCommand { Increase, Decrease, Next }
        private readonly object _encoderLock = new object();
        private volatile CalibrationParameter _selectedCalibrationParameter;
        private volatile bool _calibrationPreviewAllowed = true;
        private string _encoderLastInput = "Ultimo input: nessuno";
        private bool _encoderApplyingChange;
        private bool _encoderAudioFailureLogged;
        internal CalibrationParameter SelectedCalibrationParameter => _selectedCalibrationParameter;
        internal bool CalibrationPreviewAllowed => _calibrationPreviewAllowed;
        public string EncoderSelectionLabel => _selectedCalibrationParameter == CalibrationParameter.Minimum ? "Calibrazione: MINIMO" :
            _selectedCalibrationParameter == CalibrationParameter.Neutral ? "Calibrazione: NEUTRO" :
            _selectedCalibrationParameter == CalibrationParameter.Maximum ? "Calibrazione: MASSIMO" : "Calibrazione: NESSUNO";
        public string EncoderLastInputLabel => _encoderLastInput;
        internal bool EncoderApplyingChange => _encoderApplyingChange;
        public event EventHandler EncoderSelectionChanged;

        public float SurgeMinG { get; private set; } = float.MaxValue;
        public float SurgeMaxG { get; private set; } = float.MinValue;
        public float SwayMinG  { get; private set; } = float.MaxValue;
        public float SwayMaxG  { get; private set; } = float.MinValue;
        public float HeaveMinG { get; private set; } = float.MaxValue;
        public float HeaveMaxG { get; private set; } = float.MinValue;
        private readonly object _observationLock = new object();
        private string _observedClassKey = "";
        private int _observedSamples;
        public int ObservedSamples { get { lock (_observationLock) return _observedSamples; } }
        public float AutoSurgePeakG { get; private set; }
        public float AutoSwayPeakG { get; private set; }
        public float AutoHeavePeakG { get; private set; }
        private const int AutoWindowSamples = 600;
        private const float AutoSampleLimitG = 8f;
        private readonly float[] _autoSurgeSamples = new float[AutoWindowSamples];
        private readonly float[] _autoSwaySamples = new float[AutoWindowSamples];
        private readonly float[] _autoHeaveSamples = new float[AutoWindowSamples];
        private int _autoWindowCount;
        private int _autoWindowNext;
        private readonly Stopwatch _autoAdjustTimer = Stopwatch.StartNew();
        private readonly Stopwatch _autoSaveTimer = Stopwatch.StartNew();
        private int _autoSavePending;
        private const int AutoMinSamples = 300;
        private readonly CarMaxGLearner _carLearner = new CarMaxGLearner();
        public int CarLearningSamples { get { lock (_observationLock) return _carLearner.AcceptedSamples; } }
        public string CarLearningStatus { get { lock (_observationLock) return _carLearner.Status; } }

        private readonly SbtSerialHelper _serial = new SbtSerialHelper();
        private volatile bool _isConnected = false;
        private volatile bool _isOnTrack   = false;
        private volatile bool _switchingUserProfile;
        private readonly object _connectionLock = new object();
        private readonly SemaphoreSlim _connectionWake = new SemaphoreSlim(0, 1);
        private CancellationTokenSource _connectionCts;
        private Task _connectionTask;
        private Task _stopTask;
        private bool _stopping;
        private volatile bool _ended;
        private bool _manualConnectRequested;
        private bool _disconnectRequested;
        private bool _autoReconnectPaused;
        private int _connectionRevision;
        private const int RetryIntervalMs = 4000;

        private const int KeepAliveIntervalMs = 500;
        private int _lastSentLeftTenths  = -1;
        private int _lastSentRightTenths = -1;
        private readonly object _positionLock = new object();
        private readonly Stopwatch _keepAliveTimer = Stopwatch.StartNew();

        private volatile bool _calibrationPreviewActive;
        private volatile int _calibrationPreviewTenths;
        private bool _calibrationPending;
        // 0 = off, 1 = left command channel, 2 = right command channel.
        private volatile int _singleServoTestSide;
        private volatile int _singleServoTestTenths;
        private volatile bool _singleServoReleasePending;
        public int SingleServoTestSide => _singleServoTestSide;
        private volatile VibrationTestMode _vibrationTestMode;
        private long _vibrationTestEndTicks;
        internal VibrationTestMode ActiveVibrationTest
        {
            get { lock (_positionLock) return _vibrationTestMode; }
        }

        private float _longAccelSum = 0f;
        private float _latAccelSum  = 0f;
        private float _vertAccelSum = 0f;
        private int   _sampleCount  = 0;
        private int   _absActiveSum = 0;
        private bool _frontLeftLockSeen;
        private bool _frontRightLockSeen;
        private long _lastAbsSignalTicks;
        private long _lastFrontLeftLockTicks;
        private long _lastFrontRightLockTicks;
        private static readonly long VibrationHoldTicks = Stopwatch.Frequency / 4; // 250 ms

        private const int UpdateInterval = 3;
        private int _updateCounter = UpdateInterval + 2;

        private float _surgeSmoothed = 0f;
        private float _swaySmoothed  = 0f;
        private float _heaveSmoothed = 0f;

        // Calibration sweep state
        private bool _sweepActive      = false;
        private bool _sweepGoingUp     = true;
        private int  _sweepLeftTenths  = 0;
        private int  _sweepRightTenths = 0;

        public void Init(PluginManager pluginManager)
        {
            SimHub.Logging.Current.Info("[BeltSbtPlugin] Init");
            _selectedCalibrationParameter = CalibrationParameter.None;
            _encoderLastInput = "Ultimo input: nessuno";
            var legacySettings = this.ReadCommonSettings<SbtPluginSettings>("BeltSbtPluginSettings", () => new SbtPluginSettings())
                ?? new SbtPluginSettings();
            _userProfileStore = this.ReadCommonSettings<SbtUserProfileStore>("BeltSbtUserProfiles", () => new SbtUserProfileStore())
                ?? new SbtUserProfileStore();
            if (_userProfileStore.Items == null) _userProfileStore.Items = new List<SbtUserProfile>();
            if (_userProfileStore.Items.Count == 0)
                _userProfileStore.Items.Add(new SbtUserProfile { Name = "Predefinito", Settings = legacySettings.Copy() });
            var selected = _userProfileStore.Items.FirstOrDefault(p =>
                string.Equals(p.Name, _userProfileStore.ActiveName, StringComparison.OrdinalIgnoreCase))
                ?? _userProfileStore.Items[0];
            _userProfileStore.ActiveName = selected.Name;
            Settings = selected.Settings?.Copy() ?? legacySettings.Copy();
            ResetMinMaxG();
            if (Settings.Profiles == null) Settings.Profiles = new System.Collections.Generic.List<ProfileOverride>();
            if (Settings.LearnedCars == null) Settings.LearnedCars = new List<CarMaxGValues>();
            ActiveProfile = ProfileResolver.Resolve(Settings, "");
            // All three joystick mappings are one-shot actions, including the button.
            this.AddAction("EncoderIncreaseSelectedCalibrationValue", (a, b) => QueueEncoderCommand(EncoderCommand.Increase));
            this.AddAction("EncoderDecreaseSelectedCalibrationValue", (a, b) => QueueEncoderCommand(EncoderCommand.Decrease));
            this.AddAction("EncoderToggleNeutralMaximum", (a, b) => QueueEncoderCommand(EncoderCommand.Next));
            this.AddAction("EncoderNextCalibrationParameter", (a, b) => QueueEncoderCommand(EncoderCommand.Next));
            _serial.PortClosed += OnPortClosed;
            if (!Settings.SbtEnabled) { SimHub.Logging.Current.Info("[BeltSbtPlugin] SBT disabled."); return; }
            StartConnectionWorker();
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            bool previewAllowed = !data.GameRunning || data.GameInMenu || data.GameReplay;
            lock (_encoderLock)
            {
                if (_calibrationPreviewAllowed != previewAllowed)
                {
                    _calibrationPreviewAllowed = previewAllowed;
                    lock (_positionLock)
                        _calibrationPreviewActive = previewAllowed &&
                            _selectedCalibrationParameter != CalibrationParameter.None;
                    if (_calibrationPreviewActive) _serial.ResetVibrationState();
                    WakeConnectionWorker();
                    EncoderSelectionChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            if (_switchingUserProfile || !IsConnected || !Settings.SbtEnabled) return;
            _isOnTrack = data.GameRunning && !data.GameInMenu && data.NewData != null
                && (!data.GameReplay || Settings.UseReplayTelemetry);
            if (_isOnTrack)
            {
                if (ActiveVibrationTest != VibrationTestMode.None) CancelVibrationTest();
                string rawClass = ReadCarClass(pluginManager, data.NewData);
                string carModel = ReadCarModel(pluginManager, data.NewData);
                _activeCarModel = carModel;
                _activeCarKey = IsValidCarModel(carModel) ? carModel.Trim().ToUpperInvariant() : "";
                lock (_profileLock) ActiveProfile = ProfileResolver.Resolve(Settings, rawClass);
                _longAccelSum += (float)(data.NewData.AccelerationSurge ?? 0.0);
                _latAccelSum  += (float)(data.NewData.AccelerationSway   ?? 0.0);
                _vertAccelSum += (float)(data.NewData.AccelerationHeave  ?? 0.0);
                LiveAbsActive = data.NewData.ABSActive != 0;
                LiveBrake = (float)data.NewData.Brake;
                LiveSpeedKmh = (float)data.NewData.SpeedKmh;
                if (LiveAbsActive)
                {
                    _absActiveSum++;
                    _lastAbsSignalTicks = Stopwatch.GetTimestamp();
                    if (!_previousAbsActive) AbsActivationCount++;
                }
                _previousAbsActive = LiveAbsActive;
                var feedback = data.NewData.FeedbackData;
                FrontLockDataAvailable = feedback != null;
                LiveFrontLeftLock = feedback == null ? 0f : (float)feedback.FrontLeftWheelLock;
                LiveFrontRightLock = feedback == null ? 0f : (float)feedback.FrontRightWheelLock;
                // SimHub supplies wheel lock separately from ABS. Ignore free rolling,
                // low-speed jitter and invalid telemetry; preserve a hit over the three-frame batch.
                bool frontLockActive = false;
                if (feedback != null && data.NewData.Brake > 0.05 && data.NewData.SpeedKmh >= 10)
                {
                    if (feedback.FrontLeftWheelLock > 0.05 && !double.IsNaN(feedback.FrontLeftWheelLock))
                    {
                        _frontLeftLockSeen = true;
                        _lastFrontLeftLockTicks = Stopwatch.GetTimestamp();
                        frontLockActive = true;
                    }
                    if (feedback.FrontRightWheelLock > 0.05 && !double.IsNaN(feedback.FrontRightWheelLock))
                    {
                        _frontRightLockSeen = true;
                        _lastFrontRightLockTicks = Stopwatch.GetTimestamp();
                        frontLockActive = true;
                    }
                }
                if (frontLockActive && !_previousFrontLockActive) FrontLockActivationCount++;
                _previousFrontLockActive = frontLockActive;
                _sampleCount++;
            }
            else
            {
                lock (_profileLock) ActiveProfile = ProfileResolver.Resolve(Settings, "");
                _activeCarModel = _activeCarKey = "";
                lock (_observationLock)
                    if (_carLearner.Key.Length != 0) _carLearner.Reset("");
                FrontLockDataAvailable = false;
                LiveFrontLeftLock = LiveFrontRightLock = 0f;
                LiveAbsActive = false;
                LiveBrake = LiveSpeedKmh = 0f;
                _previousAbsActive = _previousFrontLockActive = false;
                _frontLeftLockSeen = _frontRightLockSeen = false;
                _lastAbsSignalTicks = _lastFrontLeftLockTicks = _lastFrontRightLockTicks = 0;
            }
            _updateCounter--;
            if (_updateCounter <= 0) { _updateCounter = UpdateInterval; RunSbtUpdate(); }
        }

        public void End(PluginManager pluginManager)
        {
            SimHub.Logging.Current.Info("[BeltSbtPlugin] End");
            lock (_connectionLock) _ended = true;
            StopConnectionWorkerAsync().GetAwaiter().GetResult();
            _serial.PortClosed -= OnPortClosed;
            SaveSettings();
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager) => new SettingsControl(this);

        private void QueueEncoderCommand(EncoderCommand command)
        {
            // SimHub may invoke actions without a WPF Application dispatcher. Process the
            // input directly; scalar bindings and the selection indicator marshal to the UI.
            lock (_encoderLock)
            {
                if (_ended || _switchingUserProfile || Settings == null) return;
                SimHub.Logging.Current.Info("[BeltSbtPlugin] Encoder input: " + command);
                try
                {
                    bool changed = ApplyEncoderCommand(command);
                    if (changed)
                        PlayEncoderTone(command == EncoderCommand.Next
                            ? ToneForSelection(_selectedCalibrationParameter)
                            : command == EncoderCommand.Increase ? EncoderTone.Increase : EncoderTone.Decrease);
                    _encoderLastInput = command == EncoderCommand.Increase ? "Ultimo input: destra" :
                        command == EncoderCommand.Decrease ? "Ultimo input: sinistra" : "Ultimo input: pressione";
                    EncoderSelectionChanged?.Invoke(this, EventArgs.Empty);
                }
                catch (Exception ex) { SimHub.Logging.Current.Error("[BeltSbtPlugin] Encoder action failed: " + ex.Message); }
            }
        }

        private void PlayEncoderTone(EncoderTone tone)
        {
            if (!Settings.EncoderAudioFeedbackEnabled || _encoderAudioFailureLogged) return;
            try { EncoderAudioFeedback.Play(tone); }
            catch (Exception ex)
            {
                _encoderAudioFailureLogged = true;
                SimHub.Logging.Current.Error("[BeltSbtPlugin] Encoder audio unavailable: " + ex.Message);
            }
        }

        private bool ApplyEncoderCommand(EncoderCommand command)
        {
            if (_ended || _switchingUserProfile || Settings == null) return false;
            if (command == EncoderCommand.Next)
            {
                var nextSelection = (CalibrationParameter)(((int)_selectedCalibrationParameter + 1) % 4);
                return SelectCalibrationParameterLocked(nextSelection);
            }

            var settings = Settings;
            var selected = _selectedCalibrationParameter;
            if (selected == CalibrationParameter.None) return false;
            float step = command == EncoderCommand.Increase ? 1f : -1f;
            float current = GetCalibrationAngle(selected);
            float lower = selected == CalibrationParameter.Minimum ? 0f :
                selected == CalibrationParameter.Neutral ? settings.MinimumAngle : Math.Max(90f, settings.NeutralAngle);
            float upper = selected == CalibrationParameter.Minimum ? Math.Min(90f, settings.NeutralAngle) :
                selected == CalibrationParameter.Neutral ? settings.MaximumAngle : 180f;
            float next = ClampFloat(current + step, lower, upper);
            if (next == current) return false;

            _encoderApplyingChange = true;
            try
            {
                if (selected == CalibrationParameter.Minimum) settings.MinimumAngle = next;
                else if (selected == CalibrationParameter.Neutral) settings.NeutralAngle = next;
                else settings.MaximumAngle = next;
            }
            finally { _encoderApplyingChange = false; }
            SaveSettings();
            CalibrationAngleChangedLocked(selected);
            return true;
        }

        internal void SelectCalibrationParameter(CalibrationParameter parameter)
        {
            lock (_encoderLock)
            {
                if (_ended || _switchingUserProfile || Settings == null) return;
                // Clicking the already selected card returns to no selection.
                if (parameter == _selectedCalibrationParameter) parameter = CalibrationParameter.None;
                if (parameter == _selectedCalibrationParameter) return;
                _encoderLastInput = "Ultimo input: selezione dalla pagina";
                if (!SelectCalibrationParameterLocked(parameter)) return;
                PlayEncoderTone(ToneForSelection(parameter));
            }
        }

        private bool SelectCalibrationParameterLocked(CalibrationParameter parameter)
        {
            if (_selectedCalibrationParameter == parameter) return false;
            _selectedCalibrationParameter = parameter;
            SimHub.Logging.Current.Info("[BeltSbtPlugin] Calibration selection: " + parameter);
            lock (_positionLock)
            {
                _sweepActive = false;
                _singleServoTestSide = 0;
                _singleServoReleasePending = false;
                _calibrationPreviewActive = parameter != CalibrationParameter.None && _calibrationPreviewAllowed;
                if (parameter != CalibrationParameter.None)
                    _calibrationPreviewTenths = ClampInt((int)Math.Round(GetCalibrationAngle(parameter) * 10.0), 0, 1800);
            }
            if (parameter != CalibrationParameter.None)
            {
                RequestCalibration();
                if (_calibrationPreviewActive) _serial.ResetVibrationState();
            }
            WakeConnectionWorker();
            EncoderSelectionChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        internal void CalibrationAngleChanged(CalibrationParameter parameter)
        {
            lock (_encoderLock) CalibrationAngleChangedLocked(parameter);
        }

        private void CalibrationAngleChangedLocked(CalibrationParameter parameter)
        {
            if (parameter == CalibrationParameter.None) return;
            if (parameter == _selectedCalibrationParameter)
                _calibrationPreviewTenths = ClampInt((int)Math.Round(GetCalibrationAngle(parameter) * 10.0), 0, 1800);
            RequestCalibration();
            WakeConnectionWorker();
        }

        private float GetCalibrationAngle(CalibrationParameter parameter)
        {
            return parameter == CalibrationParameter.Minimum ? Settings.MinimumAngle :
                parameter == CalibrationParameter.Neutral ? Settings.NeutralAngle : Settings.MaximumAngle;
        }

        private static EncoderTone ToneForSelection(CalibrationParameter parameter)
        {
            return parameter == CalibrationParameter.Minimum ? EncoderTone.Minimum :
                parameter == CalibrationParameter.Neutral ? EncoderTone.Neutral :
                parameter == CalibrationParameter.Maximum ? EncoderTone.Maximum : EncoderTone.None;
        }

        public void Connect()
        {
            lock (_connectionLock)
            {
                if (_ended || !Settings.SbtEnabled || IsConnected) return;
                _autoReconnectPaused = false;
                _manualConnectRequested = true;
                _connectionRevision++;
            }
            StartConnectionWorker();
            WakeConnectionWorker();
        }

        public async Task SetEnabledAsync(bool enabled)
        {
            if (enabled)
            {
                StartConnectionWorker();
                WakeConnectionWorker();
            }
            else
            {
                await StopConnectionWorkerAsync().ConfigureAwait(false);
                SelectCalibrationParameter(CalibrationParameter.None);
            }
        }

        public void AutoConnectChanged()
        {
            lock (_connectionLock) _connectionRevision++;
            WakeConnectionWorker();
        }

        private void StartConnectionWorker()
        {
            lock (_connectionLock)
            {
                if (_ended || _stopping || !Settings.SbtEnabled) return;
                if (_connectionTask != null && !_connectionTask.IsCompleted) return;
                _connectionCts?.Dispose();
                _connectionCts = new CancellationTokenSource();
                var token = _connectionCts.Token;
                _connectionTask = Task.Run(() => ConnectionLoopAsync(token));
            }
        }

        private Task StopConnectionWorkerAsync()
        {
            lock (_connectionLock)
            {
                if (_stopping && _stopTask != null) return _stopTask;
                _stopping = true;
                _connectionRevision++;
                _manualConnectRequested = false;
                _disconnectRequested = false;
                _isConnected = false;
                _isOnTrack = false;
                _frontLeftLockSeen = _frontRightLockSeen = false;
                FrontLockDataAvailable = false;
                _calibrationPreviewActive = false;
                _calibrationPending = false;
                _singleServoTestSide = 0;
                _singleServoReleasePending = false;
                _connectionCts?.Cancel();
                _stopTask = FinishStopAsync(_connectionTask, _connectionCts);
                return _stopTask;
            }
        }

        private async Task FinishStopAsync(Task worker, CancellationTokenSource cts)
        {
            try
            {
                if (worker != null) await worker.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Error("[BeltSbtPlugin] Connection worker stopped: " + ex.Message);
            }

            _serial.ResetVibrationState();
            _serial.Close();
            bool restart;
            lock (_connectionLock)
            {
                if (ReferenceEquals(_connectionTask, worker))
                {
                    _connectionTask = null;
                    _connectionCts = null;
                }
                cts?.Dispose();
                _stopping = false;
                restart = !_ended && Settings.SbtEnabled;
            }
            if (restart) StartConnectionWorker();
        }

        private void WakeConnectionWorker()
        {
            try { _connectionWake.Release(); }
            catch (SemaphoreFullException) { }
        }

        private bool AttemptStillWanted(int revision, bool manual, CancellationToken token)
        {
            lock (_connectionLock)
                return AttemptStillWantedLocked(revision, manual, token);
        }

        private bool AttemptStillWantedLocked(int revision, bool manual, CancellationToken token) =>
            !token.IsCancellationRequested && !_ended && !_stopping &&
            Settings.SbtEnabled && !_autoReconnectPaused &&
            _connectionRevision == revision && (manual || Settings.AutoConnect);

        private async Task ConnectionLoopAsync(CancellationToken token)
        {
            string lastFailure = null;
            bool scanAnnounced = false;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        bool disconnect, manual, connect;
                        int revision;
                        lock (_connectionLock)
                        {
                            disconnect = _disconnectRequested;
                            _disconnectRequested = false;
                            manual = _manualConnectRequested;
                            _manualConnectRequested = false;
                            connect = manual || (!_isConnected && !_autoReconnectPaused && Settings.AutoConnect);
                            revision = _connectionRevision;
                        }

                        if (disconnect)
                        {
                            _serial.ResetVibrationState();
                            _serial.Close();
                            scanAnnounced = false;
                            lastFailure = null;
                        }

                        if (connect && AttemptStillWanted(revision, manual, token))
                        {
                            if (!scanAnnounced)
                            {
                                SimHub.Logging.Current.Info("[BeltSbtPlugin] Scanning COM ports for MAIRA SBT.");
                                scanAnnounced = true;
                            }
                            _serial.FindDevice(token);
                            if (!AttemptStillWanted(revision, manual, token))
                            {
                                _serial.Close();
                            }
                            else
                            {
                                bool opened = _serial.DeviceFound && _serial.Open();
                                bool accepted = false;
                                if (opened)
                                {
                                    lock (_connectionLock)
                                    {
                                        accepted = AttemptStillWantedLocked(revision, manual, token);
                                        if (accepted) _isConnected = true;
                                    }
                                }
                                if (accepted)
                                {
                                    _lastSentLeftTenths = _lastSentRightTenths = -1;
                                    _keepAliveTimer.Restart();
                                    SendCalibration();
                                    SendMaxSpeed();
                                    SendInvertedArms();
                                    // A temporary USB loss must not erase the user's UI selection.
                                    _calibrationPreviewActive = _selectedCalibrationParameter != CalibrationParameter.None &&
                                        _calibrationPreviewAllowed;
                                    if (IsConnected)
                                    {
                                        SimHub.Logging.Current.Info("[BeltSbtPlugin] Connected on " + _serial.PortName + ".");
                                        scanAnnounced = false;
                                        lastFailure = null;
                                    }
                                }
                                else
                                {
                                    _serial.Close();
                                }
                                if (!IsConnected && AttemptStillWanted(revision, manual, token))
                                {
                                    string failure = _serial.LastError;
                                    if (failure != lastFailure)
                                    {
                                        SimHub.Logging.Current.Warn("[BeltSbtPlugin] Connection failed: " + failure);
                                        lastFailure = failure;
                                    }
                                }
                            }
                        }

                        if (_isConnected) _serial.CheckPortHealth();
                        bool applyCalibration, preview;
                        int previewTenths;
                        lock (_connectionLock)
                        {
                            applyCalibration = _calibrationPending;
                            _calibrationPending = false;
                            preview = _calibrationPreviewActive;
                            previewTenths = _calibrationPreviewTenths;
                        }
                        if (IsConnected)
                        {
                            if (applyCalibration) SendCalibration();
                            if (ServiceVibrationTest()) { }
                            else if (_singleServoTestSide != 0) SendSingleServoTestPosition();
                            else if (_singleServoReleasePending) ReleaseSingleServoTest();
                            else if (preview && _calibrationPreviewActive && _calibrationPreviewAllowed)
                                SendSetPosition(previewTenths, previewTenths, true);
                        }
                        if (!_switchingUserProfile && Interlocked.CompareExchange(ref _autoSavePending, 0, 0) != 0 &&
                            _autoSaveTimer.ElapsedMilliseconds >= 5000)
                        {
                            Interlocked.Exchange(ref _autoSavePending, 0);
                            try { SaveSettings(); _autoSaveTimer.Restart(); }
                            catch (Exception ex)
                            {
                                Interlocked.Exchange(ref _autoSavePending, 1);
                                SimHub.Logging.Current.Warn("[BeltSbtPlugin] Auto Max G save failed: " + ex.Message);
                            }
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        _isConnected = false;
                        _isOnTrack = false;
                        _serial.Close();
                        if (ex.Message != lastFailure)
                        {
                            SimHub.Logging.Current.Error("[BeltSbtPlugin] Connection error: " + ex.Message);
                            lastFailure = ex.Message;
                        }
                    }

                    int delay;
                    lock (_connectionLock)
                    {
                        delay = _isConnected && (_calibrationPreviewActive || _singleServoTestSide != 0 ||
                            _vibrationTestMode != VibrationTestMode.None) ? 250 :
                            _isConnected ? 1000 :
                            Settings.SbtEnabled && Settings.AutoConnect && !_autoReconnectPaused
                                ? RetryIntervalMs : Timeout.Infinite;
                    }
                    await _connectionWake.WaitAsync(delay, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _isConnected = false;
                _isOnTrack = false;
                _serial.Close();
                SimHub.Logging.Current.Error("[BeltSbtPlugin] Connection worker failed: " + ex.Message);
            }
        }

        public void SaveSettings() => SaveSettingsCore(false);

        private void SaveSettingsCore(bool duringProfileSwitch)
        {
            if (_switchingUserProfile && !duringProfileSwitch) return;
            SbtUserProfileStore profilesSnapshot;
            SbtPluginSettings activeSnapshot;
            lock (_profileLock)
            {
                if (_switchingUserProfile && !duringProfileSwitch) return;
                ActiveProfile = ProfileResolver.Resolve(Settings, ActiveProfile?.RawClass);
                lock (_userProfileLock)
                {
                    SaveActiveUserProfileLocked();
                    profilesSnapshot = _userProfileStore.Copy();
                    activeSnapshot = Settings.Copy();
                }
            }
            this.SaveCommonSettings("BeltSbtUserProfiles", profilesSnapshot);
            // Keep the previous settings key as a usable fallback for older versions.
            this.SaveCommonSettings("BeltSbtPluginSettings", activeSnapshot);
        }

        private void SaveActiveUserProfileLocked()
        {
            var active = _userProfileStore.Items.First(p => p.Name == _userProfileStore.ActiveName);
            active.Settings = Settings.Copy();
        }

        public bool CreateUserProfile(string name, string sourceName)
        {
            name = name?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 60) return false;
            lock (_profileLock)
            {
                lock (_userProfileLock)
                {
                    SaveActiveUserProfileLocked();
                    if (_userProfileStore.Items.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                        return false;
                    var source = _userProfileStore.Items.FirstOrDefault(p => p.Name == sourceName);
                    if (source == null) return false;
                    _userProfileStore.Items.Add(new SbtUserProfile { Name = name, Settings = source.Settings.Copy() });
                }
            }
            SaveSettings();
            return true;
        }

        public Task<bool> SelectUserProfileAsync(string name) => ActivateUserProfileAsync(name, true);

        private async Task<bool> ActivateUserProfileAsync(string name, bool saveCurrent)
        {
            SbtPluginSettings next;
            bool wasEnabled;
            lock (_encoderLock)
            {
                _switchingUserProfile = true;
            }
            try
            {
                lock (_profileLock)
                {
                    lock (_userProfileLock)
                    {
                        var selected = _userProfileStore.Items.FirstOrDefault(p => p.Name == name);
                        if (selected == null) return false;
                        if (saveCurrent) SaveActiveUserProfileLocked();
                        next = selected.Settings.Copy();
                        _userProfileStore.ActiveName = selected.Name;
                    }
                }
                lock (_positionLock)
                {
                    wasEnabled = Settings.SbtEnabled;
                    _isOnTrack = false;
                    _calibrationPreviewActive = false;
                    _singleServoTestSide = 0;
                    _singleServoReleasePending = false;
                    _vibrationTestMode = VibrationTestMode.None;
                    _sweepActive = false;
                    _longAccelSum = _latAccelSum = _vertAccelSum = 0f;
                    _sampleCount = _absActiveSum = 0;
                    _frontLeftLockSeen = _frontRightLockSeen = false;
                    FrontLockDataAvailable = false;
                    _surgeSmoothed = _swaySmoothed = _heaveSmoothed = 0f;
                    _lastSentLeftTenths = _lastSentRightTenths = -1;
                    Settings = next;
                    _activeCarModel = _activeCarKey = "";
                    _selectedCalibrationParameter = CalibrationParameter.None;
                    _encoderLastInput = "Ultimo input: nessuno";
                }
                EncoderSelectionChanged?.Invoke(this, EventArgs.Empty);
                ResetMinMaxG();
                lock (_observationLock) _carLearner.Reset("");
                if (Settings.Profiles == null) Settings.Profiles = new List<ProfileOverride>();
                lock (_profileLock) ActiveProfile = ProfileResolver.Resolve(Settings, "");
                if (wasEnabled != next.SbtEnabled)
                    await SetEnabledAsync(next.SbtEnabled);
                else if (next.SbtEnabled && IsConnected)
                {
                    lock (_positionLock)
                    {
                        _serial.ResetVibrationState();
                        SendCalibration();
                        SendMaxSpeed();
                        SendInvertedArms();
                        int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                        SendSetPosition(min, min, true);
                    }
                }
                AutoConnectChanged();
                SaveSettingsCore(true);
                return true;
            }
            finally { lock (_encoderLock) _switchingUserProfile = false; }
        }

        public async Task<bool> ImportUserProfileAsync(string sourceName)
        {
            lock (_profileLock)
            {
                lock (_userProfileLock)
                {
                    SaveActiveUserProfileLocked();
                    var source = _userProfileStore.Items.FirstOrDefault(p => p.Name == sourceName);
                    if (source == null || source.Name == _userProfileStore.ActiveName) return false;
                    var active = _userProfileStore.Items.First(p => p.Name == _userProfileStore.ActiveName);
                    active.Settings = source.Settings.Copy();
                }
            }
            return await ActivateUserProfileAsync(ActiveUserProfileName, false);
        }

        public async Task<bool> DeleteUserProfileAsync(string name)
        {
            bool selectAnother;
            string fallback;
            lock (_profileLock)
            {
                lock (_userProfileLock)
                {
                    if (_userProfileStore.Items.Count <= 1) return false;
                    SaveActiveUserProfileLocked();
                    var target = _userProfileStore.Items.FirstOrDefault(p => p.Name == name);
                    if (target == null) return false;
                    selectAnother = target.Name == _userProfileStore.ActiveName;
                    _userProfileStore.Items.Remove(target);
                    fallback = _userProfileStore.Items[0].Name;
                    if (selectAnother) _userProfileStore.ActiveName = fallback;
                }
            }
            if (selectAnother) return await ActivateUserProfileAsync(fallback, false);
            SaveSettings();
            return true;
        }

        public void SetProfileLimit(string category, string classKey, string axis, float? value)
        {
            if (value.HasValue && (value.Value < 0.1f || value.Value > 50f)) return;
            lock (_profileLock)
            {
                var profile = Settings.Profiles.FirstOrDefault(p => p.Category == category && p.ClassKey == classKey);
                if (profile == null)
                {
                    profile = new ProfileOverride { Category = category, ClassKey = classKey };
                    Settings.Profiles.Add(profile);
                }
                if (axis == "Surge") profile.SurgeMaxG = value;
                if (axis == "Sway") profile.SwayMaxG = value;
                if (axis == "Heave") profile.HeaveMaxG = value;
                ActiveProfile = ProfileResolver.Resolve(Settings, ActiveProfile?.RawClass);
            }
            SaveSettings();
        }

        public void GetProfileOverrideSnapshot(string category, string classKey,
            out ProfileOverride parent, out ProfileOverride child)
        {
            lock (_profileLock)
            {
                parent = Settings.Profiles.FirstOrDefault(p => p.Category == category &&
                    string.IsNullOrEmpty(p.ClassKey))?.Copy();
                child = Settings.Profiles.FirstOrDefault(p => p.Category == category &&
                    p.ClassKey == classKey)?.Copy();
            }
        }

        public void SetManualCategory(string category)
        {
            lock (_profileLock)
            {
                Settings.ManualCategory = category == "Automatico" ? "" : category;
                ActiveProfile = ProfileResolver.Resolve(Settings, ActiveProfile?.RawClass);
            }
            SaveSettings();
        }

        private static string ReadCarClass(PluginManager manager, object newData)
        {
            try
            {
                var direct = newData.GetType().GetProperty("CarClass");
                string value = direct?.GetValue(newData)?.ToString();
                if (!string.IsNullOrWhiteSpace(value)) return value;
                // SimHub also publishes this as DataCorePlugin.GameData.CarClass.
                var method = manager.GetType().GetMethods().FirstOrDefault(m =>
                {
                    var p = m.GetParameters();
                    return m.Name == "GetPropertyValue" && p.Length == 1 && p[0].ParameterType == typeof(string);
                });
                return method?.Invoke(manager, new object[] { "DataCorePlugin.GameData.CarClass" })?.ToString() ?? "";
            }
            catch { return ""; }
        }

        private static string ReadCarModel(PluginManager manager, object newData)
        {
            try
            {
                string direct = newData.GetType().GetProperty("CarModel")?.GetValue(newData)?.ToString();
                if (!string.IsNullOrWhiteSpace(direct)) return direct.Trim();
                var method = manager.GetType().GetMethods().FirstOrDefault(m =>
                {
                    var p = m.GetParameters();
                    return m.Name == "GetPropertyValue" && p.Length == 1 && p[0].ParameterType == typeof(string);
                });
                string value = method?.Invoke(manager,
                    new object[] { "DataCorePlugin.GameData.NewData.CarModel" })?.ToString();
                if (string.IsNullOrWhiteSpace(value))
                    value = method?.Invoke(manager,
                        new object[] { "DataCorePlugin.GameData.CarModel" })?.ToString();
                return value?.Trim() ?? "";
            }
            catch { return ""; }
        }

        private static bool IsValidCarModel(string model) =>
            !string.IsNullOrWhiteSpace(model) &&
            !new[] { "UNKNOWN", "NONE", "N/A", "-", "—" }
                .Contains(model.Trim().ToUpperInvariant());

        public CarMaxGValues GetCurrentCarCalibration()
        {
            string key = _activeCarKey;
            if (string.IsNullOrEmpty(key)) return null;
            lock (_profileLock)
                return Settings.LearnedCars?.FirstOrDefault(p => p.Key == key)?.Copy();
        }

        public bool ResetCurrentCarCalibration()
        {
            string key = _activeCarKey;
            if (string.IsNullOrEmpty(key)) return false;
            bool removed;
            lock (_profileLock)
                removed = Settings.LearnedCars?.RemoveAll(p => p.Key == key) > 0;
            lock (_observationLock) _carLearner.Reset(key);
            if (removed) SaveSettings();
            return removed;
        }

        public void Disconnect()
        {
            bool workerExists;
            lock (_connectionLock)
            {
                _autoReconnectPaused = true;
                _manualConnectRequested = false;
                _disconnectRequested = true;
                _connectionRevision++;
                _isConnected = false;
                _isOnTrack = false;
                _frontLeftLockSeen = _frontRightLockSeen = false;
                FrontLockDataAvailable = false;
                _calibrationPreviewActive = false;
                _calibrationPending = false;
                _singleServoTestSide = 0;
                _singleServoReleasePending = false;
                _vibrationTestMode = VibrationTestMode.None;
                _lastSentLeftTenths = _lastSentRightTenths = -1;
                workerExists = _connectionTask != null;
            }
            if (workerExists) WakeConnectionWorker();
            else _serial.Close();
            SelectCalibrationParameter(CalibrationParameter.None);
            SimHub.Logging.Current.Info("[BeltSbtPlugin] Disconnected manually; automatic reconnect paused.");
        }

        private void OnPortClosed(object sender, EventArgs e)
        {
            bool wasConnected;
            lock (_connectionLock)
            {
                wasConnected = _isConnected;
                _isConnected = false;
                _isOnTrack = false;
                _frontLeftLockSeen = _frontRightLockSeen = false;
                FrontLockDataAvailable = false;
                _calibrationPreviewActive = false;
                _singleServoTestSide = 0;
                _singleServoReleasePending = false;
                _vibrationTestMode = VibrationTestMode.None;
                _lastSentLeftTenths = _lastSentRightTenths = -1;
            }
            if (wasConnected) SimHub.Logging.Current.Warn("[BeltSbtPlugin] Port closed unexpectedly; reconnect scheduled.");
            // Keep the selected angle editable while USB is absent.
            EncoderSelectionChanged?.Invoke(this, EventArgs.Empty);
            WakeConnectionWorker();
        }

        public void RequestCalibration()
        {
            lock (_connectionLock)
            {
                // Connect already sends the current calibration; no stale pending copy is needed.
                if (!_isConnected) return;
                _calibrationPending = true;
            }
            WakeConnectionWorker();
        }

        public void BeginCalibrationPreview(float angle)
        {
            if (!_isConnected) return;
            StopSingleServoTest();
            _singleServoReleasePending = false;
            _sweepActive = false;
            _calibrationPreviewTenths = ClampInt((int)Math.Round(angle * 10.0), 0, 1800);
            _calibrationPreviewActive = true;
            WakeConnectionWorker();
        }

        public void UpdateCalibrationPreview(float angle)
        {
            if (!_calibrationPreviewActive) return;
            _calibrationPreviewTenths = ClampInt((int)Math.Round(angle * 10.0), 0, 1800);
            WakeConnectionWorker();
        }

        public void EndCalibrationPreview()
        {
            _calibrationPreviewActive = false;
            WakeConnectionWorker();
        }

        public void SendCalibration()
        {
            if (!_isConnected) return;
            int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0,    900);
            int neu = ClampInt((int)Math.Round(Settings.NeutralAngle * 10.0), 0,   1800);
            int max = ClampInt((int)Math.Round(Settings.MaximumAngle * 10.0), 900, 1800);
            neu = ClampInt(neu, min, max);
            _serial.WriteLine(string.Format("NL{0:D4}R{0:D4}", neu));
            _serial.WriteLine(string.Format("AL{0:D4}R{0:D4}", min));
            _serial.WriteLine(string.Format("BL{0:D4}R{0:D4}", max));
        }

        public void SendMaxSpeed()
        {
            if (!_isConnected) return;
            // MaxMotorSpeed is in deg/s; firmware expects tenths-of-a-degree/s, clamped to [50, 2400].
            int v = ClampInt((int)Math.Round(Settings.MaxMotorSpeed * 10.0), 50, 2400);
            _serial.WriteLine(string.Format("ML{0:D4}R{0:D4}", v));
        }

        public void SendInvertedArms()
        {
            if (!_isConnected) return;
            _serial.SendInvertedArms(Settings.InvertedArms);
        }

        public void ApplyServoRoutingChange(bool updateFirmware)
        {
            if (updateFirmware) SelectCalibrationParameter(CalibrationParameter.None);
            lock (_positionLock)
            {
                if (!updateFirmware)
                {
                    // Keep a channel test running so the selected physical servo changes immediately.
                    if (_singleServoTestSide != 0) WakeConnectionWorker();
                    return;
                }
                _singleServoTestSide = 0;
                _singleServoReleasePending = false;
                _calibrationPreviewActive = false;
                _sweepActive = false;
                if (!IsConnected) return;
                SendInvertedArms();
                int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                SendSetPosition(min, min, true);
            }
        }

        public void ResetMinMaxG()
        {
            lock (_observationLock) ResetObservedLocked();
        }

        private void ResetObservedLocked()
        {
            SurgeMinG = float.MaxValue; SurgeMaxG = float.MinValue;
            SwayMinG  = float.MaxValue; SwayMaxG  = float.MinValue;
            HeaveMinG = float.MaxValue; HeaveMaxG = float.MinValue;
            _observedSamples = 0;
            _observedClassKey = "";
            _autoWindowCount = _autoWindowNext = 0;
            AutoSurgePeakG = AutoSwayPeakG = AutoHeavePeakG = 0f;
            _autoAdjustTimer.Restart();
        }

        private void RecordObservedG(float surge, float sway, float heave, ResolvedProfile profile)
        {
            if (float.IsNaN(surge) || float.IsInfinity(surge) ||
                float.IsNaN(sway) || float.IsInfinity(sway) ||
                float.IsNaN(heave) || float.IsInfinity(heave)) return;

            float surgePeak = 0f, swayPeak = 0f, heavePeak = 0f, heaveRange = 0f;
            bool adjust = false;
            lock (_observationLock)
            {
                string key = profile.Category + "|" + profile.ClassKey;
                if (key != _observedClassKey)
                {
                    ResetObservedLocked();
                    _observedClassKey = key;
                }
                SurgeMinG = Math.Min(SurgeMinG, surge); SurgeMaxG = Math.Max(SurgeMaxG, surge);
                SwayMinG = Math.Min(SwayMinG, sway); SwayMaxG = Math.Max(SwayMaxG, sway);
                HeaveMinG = Math.Min(HeaveMinG, heave); HeaveMaxG = Math.Max(HeaveMaxG, heave);
                // Keep raw extrema visible, but never train on implausible impact/telemetry spikes.
                if (Math.Abs(surge) <= AutoSampleLimitG && Math.Abs(sway) <= AutoSampleLimitG &&
                    Math.Abs(heave) <= AutoSampleLimitG)
                {
                    _autoSurgeSamples[_autoWindowNext] = surge;
                    _autoSwaySamples[_autoWindowNext] = sway;
                    _autoHeaveSamples[_autoWindowNext] = heave;
                    _autoWindowNext = (_autoWindowNext + 1) % AutoWindowSamples;
                    _autoWindowCount = Math.Min(_autoWindowCount + 1, AutoWindowSamples);
                    _observedSamples++;
                }
                if (Settings.AutoMaxG && Settings.AutoMaxGBehavior == AutoMaxGBehavior.Continuous &&
                    _observedSamples >= AutoMinSamples &&
                    _autoAdjustTimer.ElapsedMilliseconds >= 1000)
                {
                    // The 5th–95th percentile over a rolling window ignores brief collisions.
                    RobustRange(_autoSurgeSamples, _autoWindowCount, out float surgeLow, out float surgeHigh);
                    RobustRange(_autoSwaySamples, _autoWindowCount, out float swayLow, out float swayHigh);
                    RobustRange(_autoHeaveSamples, _autoWindowCount, out float heaveLow, out float heaveHigh);
                    surgePeak = Math.Max(Math.Abs(surgeLow), Math.Abs(surgeHigh));
                    swayPeak = Math.Max(Math.Abs(swayLow), Math.Abs(swayHigh));
                    heavePeak = Math.Max(Math.Abs(heaveLow), Math.Abs(heaveHigh));
                    heaveRange = heaveHigh - heaveLow;
                    AutoSurgePeakG = surgePeak;
                    AutoSwayPeakG = swayPeak;
                    AutoHeavePeakG = heavePeak;
                    _autoAdjustTimer.Restart();
                    adjust = true;
                }
            }
            if (adjust) ApplyAutoMaxG(profile, surgePeak, swayPeak, heavePeak, heaveRange);
        }

        private static void RobustRange(float[] samples, int count, out float low, out float high)
        {
            var sorted = new float[count];
            Array.Copy(samples, sorted, count);
            Array.Sort(sorted);
            low = sorted[(int)Math.Floor((count - 1) * 0.05)];
            high = sorted[(int)Math.Ceiling((count - 1) * 0.95)];
        }

        private void ApplyAutoMaxG(ResolvedProfile observedProfile, float surgePeak, float swayPeak,
            float heavePeak, float heaveRange)
        {
            var settings = Settings;
            if (!settings.AutoMaxG || settings.AutoMaxGBehavior != AutoMaxGBehavior.Continuous ||
                _switchingUserProfile) return;
            lock (_profileLock)
            {
                if (!ReferenceEquals(settings, Settings) || ActiveProfile == null ||
                    ActiveProfile.Category != observedProfile.Category ||
                    ActiveProfile.ClassKey != observedProfile.ClassKey) return;

                float surgeLimit = surgePeak >= 0.25f
                    ? ApproachAutoLimit(ActiveProfile.SurgeMaxG, ClampFloat(surgePeak * 1.2f, 0.5f, 50f))
                    : ActiveProfile.SurgeMaxG;
                float swayLimit = swayPeak >= 0.25f
                    ? ApproachAutoLimit(ActiveProfile.SwayMaxG, ClampFloat(swayPeak * 1.2f, 0.5f, 50f))
                    : ActiveProfile.SwayMaxG;
                // Heave can contain a steady gravity component; wait for real variation.
                float heaveLimit = heaveRange >= 0.25f
                    ? ApproachAutoLimit(ActiveProfile.HeaveMaxG, ClampFloat(heavePeak * 1.2f, 1.5f, 50f))
                    : ActiveProfile.HeaveMaxG;
                bool surgeChanged = surgeLimit != ActiveProfile.SurgeMaxG;
                bool swayChanged = swayLimit != ActiveProfile.SwayMaxG;
                bool heaveChanged = heaveLimit != ActiveProfile.HeaveMaxG;
                if (!surgeChanged && !swayChanged && !heaveChanged) return;

                if (observedProfile.Category == ProfileResolver.Default)
                {
                    if (surgeChanged) settings.SurgeMaxG = surgeLimit;
                    if (swayChanged) settings.SwayMaxG = swayLimit;
                    if (heaveChanged) settings.HeaveMaxG = heaveLimit;
                }
                else
                {
                    if (settings.Profiles == null) settings.Profiles = new List<ProfileOverride>();
                    var target = settings.Profiles.FirstOrDefault(p => p.Category == observedProfile.Category &&
                        p.ClassKey == observedProfile.ClassKey);
                    if (target == null)
                    {
                        target = new ProfileOverride { Category = observedProfile.Category,
                            ClassKey = observedProfile.ClassKey };
                        settings.Profiles.Add(target);
                    }
                    if (surgeChanged) target.SurgeMaxG = surgeLimit;
                    if (swayChanged) target.SwayMaxG = swayLimit;
                    if (heaveChanged) target.HeaveMaxG = heaveLimit;
                }
                ActiveProfile = ProfileResolver.Resolve(settings, observedProfile.RawClass);
                Interlocked.Exchange(ref _autoSavePending, 1);
            }
        }

        private static float ApproachAutoLimit(float current, float target)
        {
            if (Math.Abs(current - target) < 0.05f) return current;
            return target < current ? Math.Max(target, current * 0.85f)
                : Math.Min(target, current * 1.15f);
        }

        private void RecordCarG(float surge, float sway, float heave)
        {
            var settings = Settings;
            if (!settings.AutoMaxG || settings.AutoMaxGBehavior != AutoMaxGBehavior.StablePerCar ||
                _switchingUserProfile) return;
            string key = _activeCarKey;
            if (string.IsNullOrEmpty(key)) return;
            lock (_profileLock)
                if (settings.LearnedCars != null && settings.LearnedCars.Any(p => p.Key == key)) return;

            float surgeLimit, swayLimit, heaveLimit;
            bool ready;
            lock (_observationLock)
            {
                if (_carLearner.Key != key) _carLearner.Reset(key);
                ready = _carLearner.Add(surge, sway, heave, LiveSpeedKmh,
                    out surgeLimit, out swayLimit, out heaveLimit);
            }
            if (!ready) return;

            lock (_profileLock)
            {
                if (!ReferenceEquals(settings, Settings) || _activeCarKey != key ||
                    !settings.AutoMaxG || settings.AutoMaxGBehavior != AutoMaxGBehavior.StablePerCar) return;
                if (settings.LearnedCars == null) settings.LearnedCars = new List<CarMaxGValues>();
                if (settings.LearnedCars.Any(p => p.Key == key)) return;
                settings.LearnedCars.Add(new CarMaxGValues
                {
                    Key = key, Model = _activeCarModel,
                    SurgeMaxG = surgeLimit, SwayMaxG = swayLimit, HeaveMaxG = heaveLimit
                });
            }
            Interlocked.Exchange(ref _autoSavePending, 1);
            SimHub.Logging.Current.Info("[BeltSbtPlugin] Fixed Max G learned for " + _activeCarModel +
                $": Surge {surgeLimit:0.00}, Sway {swayLimit:0.00}, Heave {heaveLimit:0.00}.");
        }

        public void StartCalibrationSweep()
        {
            if (!IsConnected) return;
            StopSingleServoTest();
            lock (_positionLock)
            {
                if (!IsConnected) return;
                _singleServoReleasePending = false;
                _calibrationPreviewActive = false;
                // The sliders only edit settings; apply them when the user starts the sweep.
                SendCalibration();
                int minTenths = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                _sweepLeftTenths  = minTenths;
                _sweepRightTenths = minTenths;
                _sweepGoingUp     = true;
                _sweepActive      = true;
            }
            WakeConnectionWorker();
        }

        public bool StartSingleServoTest(bool left, float angle)
        {
            if (!IsConnected) return false;
            SelectCalibrationParameter(CalibrationParameter.None);
            lock (_positionLock)
            {
                if (!IsConnected) return false;
                _calibrationPreviewActive = false;
                _sweepActive = false;
                _singleServoTestTenths = ClampTestAngle(angle);
                _singleServoReleasePending = false;
                _singleServoTestSide = left ? 1 : 2;
            }
            _serial.ResetVibrationState();
            WakeConnectionWorker();
            return true;
        }

        public void UpdateSingleServoTest(float angle)
        {
            if (_singleServoTestSide == 0) return;
            _singleServoTestTenths = ClampTestAngle(angle);
            WakeConnectionWorker();
        }

        public void StopSingleServoTest()
        {
            lock (_positionLock)
            {
                if (_singleServoTestSide == 0) return;
                _singleServoTestSide = 0;
                _singleServoReleasePending = IsConnected;
            }
            WakeConnectionWorker();
        }

        // Diagnostic pulse uses the same serial worker and E command as the real effects.
        // It runs only without game telemetry and restores the relaxed position afterward.
        internal bool StartVibrationTest(VibrationTestMode mode)
        {
            if (mode == VibrationTestMode.None || !IsConnected || _isOnTrack) return false;
            SelectCalibrationParameter(CalibrationParameter.None);
            StopSingleServoTest();
            lock (_positionLock)
            {
                if (!IsConnected || _isOnTrack) return false;
                _calibrationPreviewActive = false;
                _singleServoReleasePending = false;
                _sweepActive = false;
                _vibrationTestEndTicks = Stopwatch.GetTimestamp() + 3L * Stopwatch.Frequency;
                _vibrationTestMode = mode;
                _vibrationCommandStatus = "Prova vibrazione in corso (3 Hz)";
            }
            WakeConnectionWorker();
            return true;
        }

        private void CancelVibrationTest()
        {
            lock (_positionLock)
            {
                if (_vibrationTestMode == VibrationTestMode.None) return;
                _vibrationTestMode = VibrationTestMode.None;
                _serial.ResetVibrationState();
                _vibrationCommandStatus = "Prova vibrazione terminata";
            }
            WakeConnectionWorker();
        }

        private bool ServiceVibrationTest()
        {
            lock (_positionLock)
            {
                var mode = _vibrationTestMode;
                if (mode == VibrationTestMode.None) return false;
                if (_isOnTrack || Stopwatch.GetTimestamp() >= _vibrationTestEndTicks)
                {
                    _vibrationTestMode = VibrationTestMode.None;
                    _serial.ResetVibrationState();
                    _vibrationCommandStatus = "Prova vibrazione terminata";
                    if (!_isOnTrack)
                    {
                        int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                        SendSetPosition(min, min, true);
                    }
                    return false;
                }

                int neutral = ClampTestAngle(Settings.NeutralAngle);
                SendSetPosition(neutral, neutral, true); // also keeps firmware watchdog alive
                int leftAmp = mode == VibrationTestMode.Both ?
                    ClampInt((int)Math.Round(Settings.AbsAmplitude), 0, 60) :
                    mode == VibrationTestMode.Left ? ClampInt((int)Math.Round(Settings.FrontLockAmplitude), 0, 60) : 0;
                int rightAmp = mode == VibrationTestMode.Both ? leftAmp :
                    mode == VibrationTestMode.Right ? ClampInt((int)Math.Round(Settings.FrontLockAmplitude), 0, 60) : 0;
                bool swapSides = Settings.SwapLeftRightServos != Settings.InvertedArms;
                if (swapSides)
                {
                    int originalLeft = leftAmp;
                    leftAmp = rightAmp;
                    rightAmp = originalLeft;
                }
                // Three hertz stays within the configured servo speed more readily than 10 Hz.
                _serial.SendVibrationEffect(leftAmp > 0 ? 3 : 0, leftAmp,
                    rightAmp > 0 ? 3 : 0, rightAmp);
                return true;
            }
        }

        private int ClampTestAngle(float angle)
        {
            int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
            int max = ClampInt((int)Math.Round(Settings.MaximumAngle * 10.0), 900, 1800);
            return ClampInt((int)Math.Round(angle * 10.0), min, max);
        }

        private void SendSingleServoTestPosition()
        {
            lock (_positionLock)
            {
                int side = _singleServoTestSide;
                if (side == 0 || !IsConnected) return;
                int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                int target = ClampTestAngle(_singleServoTestTenths / 10f);
                // Test the selected command channel through the same routing as telemetry.
                SendSetPosition(side == 1 ? target : min,
                    side == 2 ? target : min, true);
            }
        }

        private void ReleaseSingleServoTest()
        {
            lock (_positionLock)
            {
                if (!_singleServoReleasePending || _singleServoTestSide != 0 || !IsConnected) return;
                int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                SendSetPosition(min, min, true);
                _singleServoReleasePending = false;
            }
        }

        private void SendSetPosition(int leftTenths, int rightTenths, bool previewCommand = false)
        {
            lock (_positionLock)
            {
                if ((_switchingUserProfile || _calibrationPreviewActive || _singleServoTestSide != 0 || _singleServoReleasePending)
                    && !previewCommand) return;
                int min = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                int max = ClampInt((int)Math.Round(Settings.MaximumAngle * 10.0), 900, 1800);
                leftTenths = ClampInt(leftTenths, min, max);
                rightTenths = ClampInt(rightTenths, min, max);
                // Only exchange the serial targets; neither target angle is mirrored.
                if (Settings.SwapLeftRightServos)
                {
                    int originalLeft = leftTenths;
                    leftTenths = rightTenths;
                    rightTenths = originalLeft;
                }
                if (leftTenths == _lastSentLeftTenths && rightTenths == _lastSentRightTenths
                        && _keepAliveTimer.ElapsedMilliseconds < KeepAliveIntervalMs) return;
                _lastSentLeftTenths = leftTenths;
                _lastSentRightTenths = rightTenths;
                _keepAliveTimer.Restart();
                _serial.WriteLine(string.Format("SL{0:D4}R{1:D4}", leftTenths, rightTenths));
            }
        }

        private void RunSbtUpdate()
        {
            if (!_isConnected) return;

            // Manual preview and single-servo test own the targets until stopped.
            if (_calibrationPreviewActive || _singleServoTestSide != 0 || _singleServoReleasePending ||
                _vibrationTestMode != VibrationTestMode.None)
            {
                if (_calibrationPreviewActive) _serial.ResetVibrationState();
                _longAccelSum = _latAccelSum = _vertAccelSum = 0f;
                _sampleCount = _absActiveSum = 0;
                _frontLeftLockSeen = _frontRightLockSeen = false;
                return;
            }

            // Calibration sweep takes full priority — runs even when not on track.
            if (_sweepActive)
            {
                int minTenths  = ClampInt((int)Math.Round(Settings.MinimumAngle  * 10.0), 0,    900);
                int maxTenths  = ClampInt((int)Math.Round(Settings.MaximumAngle  * 10.0), 900, 1800);
                // Step size: motor speed (deg/s) → tenths/s → tenths/update at ~20 Hz
                int stepTenths = Math.Max(1, (int)Math.Round(Settings.MaxMotorSpeed * 10.0 / 20.0));

                if (_sweepGoingUp)
                {
                    _sweepLeftTenths  = Math.Min(_sweepLeftTenths  + stepTenths, maxTenths);
                    _sweepRightTenths = Math.Min(_sweepRightTenths + stepTenths, maxTenths);
                    if (_sweepLeftTenths >= maxTenths && _sweepRightTenths >= maxTenths)
                        _sweepGoingUp = false;
                }
                else
                {
                    _sweepLeftTenths  = Math.Max(_sweepLeftTenths  - stepTenths, minTenths);
                    _sweepRightTenths = Math.Max(_sweepRightTenths - stepTenths, minTenths);
                    if (_sweepLeftTenths <= minTenths && _sweepRightTenths <= minTenths)
                        _sweepActive = false;
                }

                SendSetPosition(_sweepLeftTenths, _sweepRightTenths);
                return;
            }

            if (!_isOnTrack)
            {
                int offMin = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0, 900);
                SendSetPosition(offMin, offMin);
                _serial.ResetVibrationState();
                _vibrationCommandStatus = "Vibrazione non richiesta: dati di gioco inattivi";
                return;
            }

            if (_sampleCount == 0) return;

            float longAccel = _longAccelSum / _sampleCount;
            float latAccel  = _latAccelSum  / _sampleCount;
            float vertAccel = _vertAccelSum / _sampleCount;
            long nowTicks = Stopwatch.GetTimestamp();
            // A single telemetry pulse is shorter than a vibration cycle. Hold it briefly
            // so the servo can complete perceptible motion without another worker/timer.
            bool absActive = _absActiveSum > 0 ||
                (_lastAbsSignalTicks != 0 && nowTicks - _lastAbsSignalTicks < VibrationHoldTicks);
            bool frontLeftLocked = _frontLeftLockSeen ||
                (_lastFrontLeftLockTicks != 0 && nowTicks - _lastFrontLeftLockTicks < VibrationHoldTicks);
            bool frontRightLocked = _frontRightLockSeen ||
                (_lastFrontRightLockTicks != 0 && nowTicks - _lastFrontRightLockTicks < VibrationHoldTicks);

            _longAccelSum = _latAccelSum = _vertAccelSum = 0f;
            _sampleCount = 0; _absActiveSum = 0;
            _frontLeftLockSeen = _frontRightLockSeen = false;

            float surgeG = longAccel / SbtMath.OneG;
            float swayG  = latAccel  / SbtMath.OneG;
            float heaveG = vertAccel / SbtMath.OneG;
            LiveSurgeG = surgeG;
            LiveSwayG = swayG;
            LiveHeaveG = heaveG;

            ResolvedProfile profile;
            lock (_profileLock) profile = ActiveProfile ?? ProfileResolver.Resolve(Settings, "");
            RecordObservedG(surgeG, swayG, heaveG, profile);
            RecordCarG(surgeG, swayG, heaveG);
            lock (_profileLock) profile = ActiveProfile ?? profile;
            float surgeScale = profile.SurgeMaxG, swayScale = profile.SwayMaxG, heaveScale = profile.HeaveMaxG;
            if (Settings.AutoMaxG && Settings.AutoMaxGBehavior == AutoMaxGBehavior.StablePerCar &&
                !string.IsNullOrEmpty(_activeCarKey))
            {
                lock (_profileLock)
                {
                    var car = Settings.LearnedCars?.FirstOrDefault(p => p.Key == _activeCarKey);
                    if (car != null && ValidCarLimit(car.SurgeMaxG) &&
                        ValidCarLimit(car.SwayMaxG) && ValidCarLimit(car.HeaveMaxG))
                    {
                        surgeScale = car.SurgeMaxG;
                        swayScale = car.SwayMaxG;
                        heaveScale = car.HeaveMaxG;
                    }
                }
            }
            EffectiveSurgeMaxG = surgeScale;
            EffectiveSwayMaxG = swayScale;
            EffectiveHeaveMaxG = heaveScale;
            float surgeNorm = Settings.SurgeEnabled ? ClampFloat(surgeG / surgeScale, -1f, 1f) : 0f;
            float swayNorm  = Settings.SwayEnabled  ? ClampFloat(swayG / swayScale, -1f, 1f) : 0f;
            float heaveNorm = Settings.HeaveEnabled ? ClampFloat(heaveG / heaveScale, -1f, 1f) : 0f;

            surgeNorm = SbtMath.ApplyDeadZone(surgeNorm, Settings.SurgeDeadZone);
            swayNorm  = SbtMath.ApplyDeadZone(swayNorm,  Settings.SwayDeadZone);
            heaveNorm = SbtMath.ApplyDeadZone(heaveNorm, Settings.HeaveDeadZone);

            surgeNorm = SbtMath.ApplyCurve(surgeNorm, Settings.SurgeCurve);
            swayNorm  = SbtMath.ApplyCurve(swayNorm,  Settings.SwayCurve);
            heaveNorm = SbtMath.ApplyCurve(heaveNorm, Settings.HeaveCurve);

            if (Settings.SurgeInvert) surgeNorm = -surgeNorm;
            if (Settings.SwayInvert)  swayNorm  = -swayNorm;
            if (Settings.HeaveInvert) heaveNorm = -heaveNorm;

            surgeNorm = SbtMath.ApplySmoothing(surgeNorm, ref _surgeSmoothed, Settings.SurgeSmoothing);
            swayNorm  = SbtMath.ApplySmoothing(swayNorm,  ref _swaySmoothed,  Settings.SwaySmoothing);
            heaveNorm = SbtMath.ApplySmoothing(heaveNorm, ref _heaveSmoothed, Settings.HeaveSmoothing);

            // In tighten-only mode the sway axis only tightens the outside belt;
            // the inside belt contribution is clamped to zero.
            float swayLeft  = Settings.SwayTightenOnly ? ClampFloat(-swayNorm, 0f, 1f) : -swayNorm;
            float swayRight = Settings.SwayTightenOnly ? ClampFloat( swayNorm, 0f, 1f) :  swayNorm;

            float leftCombined  = surgeNorm + heaveNorm + swayLeft;
            float rightCombined = surgeNorm + heaveNorm + swayRight;

            float limitedLeft  = SbtMath.SoftLimiter(leftCombined);
            float limitedRight = SbtMath.SoftLimiter(rightCombined);

            int minimumTenths = ClampInt((int)Math.Round(Settings.MinimumAngle * 10.0), 0,    900);
            int neutralTenths = ClampInt((int)Math.Round(Settings.NeutralAngle * 10.0), 0,   1800);
            int maximumTenths = ClampInt((int)Math.Round(Settings.MaximumAngle * 10.0), 900, 1800);
            neutralTenths = ClampInt(neutralTenths, minimumTenths, maximumTenths);

            int leftT  = limitedLeft  >= 0f
                ? ClampInt((int)Math.Round(limitedLeft  * (maximumTenths - neutralTenths) + neutralTenths), minimumTenths, maximumTenths)
                : ClampInt((int)Math.Round(limitedLeft  * (neutralTenths - minimumTenths) + neutralTenths), minimumTenths, maximumTenths);

            int rightT = limitedRight >= 0f
                ? ClampInt((int)Math.Round(limitedRight * (maximumTenths - neutralTenths) + neutralTenths), minimumTenths, maximumTenths)
                : ClampInt((int)Math.Round(limitedRight * (neutralTenths - minimumTenths) + neutralTenths), minimumTenths, maximumTenths);

            // A test may start while an update is being calculated; do not restart vibration.
            if (_singleServoTestSide != 0 || _singleServoReleasePending)
            {
                _serial.ResetVibrationState();
                return;
            }

            int leftFreq = 0, leftAmp = 0, rightFreq = 0, rightAmp = 0;
            if (Settings.FrontLockEffectEnabled)
            {
                int lockFreq = ClampInt((int)Math.Round(Settings.FrontLockFrequency), 1, 15);
                int lockAmp = ClampInt((int)Math.Round(Settings.FrontLockAmplitude), 0, 60);
                // Match the same logical-to-physical routing used by the position commands.
                bool swapSides = Settings.SwapLeftRightServos != Settings.InvertedArms;
                if (swapSides)
                {
                    if (frontLeftLocked) { rightFreq = lockFreq; rightAmp = lockAmp; }
                    if (frontRightLocked) { leftFreq = lockFreq; leftAmp = lockAmp; }
                }
                else
                {
                    if (frontLeftLocked) { leftFreq = lockFreq; leftAmp = lockAmp; }
                    if (frontRightLocked) { rightFreq = lockFreq; rightAmp = lockAmp; }
                }
            }
            // ABS remains the higher-priority vibration when both effects are active.
            if (Settings.AbsEffectEnabled && absActive)
            {
                leftFreq = rightFreq = ClampInt((int)Math.Round(Settings.AbsFrequency), 1, 15);
                leftAmp = rightAmp = ClampInt((int)Math.Round(Settings.AbsAmplitude), 0, 60);
            }
            lock (_positionLock)
            {
                if (_vibrationTestMode != VibrationTestMode.None) return;
                if (leftAmp > 0 || rightAmp > 0)
                {
                    _serial.SendVibrationEffect(leftFreq, leftAmp, rightFreq, rightAmp);
                    _vibrationCommandStatus = absActive && Settings.AbsEffectEnabled ? "ABS: vibrazione richiesta" :
                        "Bloccaggio: vibrazione richiesta";
                }
                else
                {
                    _serial.ResetVibrationState();
                    _vibrationCommandStatus = "Vibrazione non richiesta";
                }
            }

            bool physicalSidesSwapped = Settings.SwapLeftRightServos != Settings.InvertedArms;
            LiveLeftDegrees = (physicalSidesSwapped ? rightT : leftT) / 10f;
            LiveRightDegrees = (physicalSidesSwapped ? leftT : rightT) / 10f;
            SendSetPosition(leftT, rightT);
        }

        private static int ClampInt(int value, int min, int max)
            => value < min ? min : (value > max ? max : value);

        private static bool ValidCarLimit(float value) => !float.IsNaN(value) &&
            !float.IsInfinity(value) && value >= 0.1f && value <= 50f;

        private static float ClampFloat(float value, float min, float max)
            => value < min ? min : (value > max ? max : value);
    }
}

