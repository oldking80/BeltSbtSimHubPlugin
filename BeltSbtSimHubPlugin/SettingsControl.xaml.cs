using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace BeltSbtSimHubPlugin
{
    public partial class SettingsControl : UserControl
    {
        public BeltSbtPlugin Plugin { get; }
        private readonly DispatcherTimer _refreshTimer;
        private readonly DispatcherTimer _saveTimer;
        private string _shownProfile = "";
        private bool _uiReady;
        private bool _rebindingSettings;
        private bool _updatingUserProfileUi;
        private bool _profileOperationBusy;
        private bool _updatingAutoMaxGUi;
        private SbtPluginSettings _boundSettings;

        public SettingsControl(BeltSbtPlugin plugin)
        {
            Plugin = plugin;
            InitializeComponent();
            DataContext = plugin.Settings;
            ServoTestAngleSlider.Value = Math.Max(0, Math.Min(180, plugin.Settings.NeutralAngle));
            _boundSettings = plugin.Settings;
            RefreshAutoMaxGMode();
            RefreshUserProfileControls();
            UserProfileMessage.Text = "Ogni profilo conserva connessione, calibrazione, effetti e profili AMS2.";
            foreach (var category in ProfileResolver.Categories) CategoryBox.Items.Add(category);
            CategoryBox.SelectedItem = string.IsNullOrEmpty(plugin.Settings.ManualCategory)
                ? "Automatico" : plugin.Settings.ManualCategory;
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); Plugin.SaveSettings(); };
            _boundSettings.PropertyChanged += Settings_PropertyChanged;
            Plugin.EncoderSelectionChanged += EncoderSelection_Changed;
            Refresh(true);
            _uiReady = true;
            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _refreshTimer.Tick += (s, e) => Refresh(false);
            _refreshTimer.Start();
            Unloaded += (s, e) =>
            {
                Plugin.StopSingleServoTest();
                _refreshTimer.Stop();
                if (_saveTimer.IsEnabled) { _saveTimer.Stop(); Plugin.SaveSettings(); }
                _boundSettings.PropertyChanged -= Settings_PropertyChanged;
                Plugin.EncoderSelectionChanged -= EncoderSelection_Changed;
            };
        }

        private void EncoderSelection_Changed(object sender, EventArgs e)
        {
            if (Dispatcher.CheckAccess()) RefreshEncoderValuesAndIndicator();
            else Dispatcher.BeginInvoke(new Action(RefreshEncoderValuesAndIndicator));
        }

        private void RefreshEncoderValuesAndIndicator()
        {
            // Keep the Text bindings intact and explicitly refresh them on the WPF thread.
            foreach (var box in new[] { MinimumBox, NeutralBox, MaximumBox })
                BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateTarget();
            RefreshEncoderIndicator();
        }

        private void RefreshEncoderIndicator()
        {
            EncoderSelectionText.Text = Plugin.EncoderSelectionLabel;
            EncoderLastInputText.Text = Plugin.EncoderLastInputLabel;
            var selected = Plugin.SelectedCalibrationParameter;
            bool minimum = selected == CalibrationParameter.Minimum;
            bool neutral = selected == CalibrationParameter.Neutral;
            bool maximum = selected == CalibrationParameter.Maximum;
            SelectMinimumButton.IsEnabled = SelectNeutralButton.IsEnabled = SelectMaximumButton.IsEnabled = true;
            // Selection controls servo preview; editing calibration is always available.
            MinimumAngleSlider.IsEnabled = MinimumBox.IsEnabled = true;
            NeutralAngleSlider.IsEnabled = NeutralBox.IsEnabled = true;
            MaximumAngleSlider.IsEnabled = MaximumBox.IsEnabled = true;
            var accent = (Brush)FindResource("Accent");
            var inactive = Brushes.DimGray;
            MinimumCalibrationCard.BorderBrush = minimum ? accent : inactive;
            NeutralCalibrationCard.BorderBrush = neutral ? accent : inactive;
            MaximumCalibrationCard.BorderBrush = maximum ? accent : inactive;
            MinimumCalibrationCard.Background = minimum ? new SolidColorBrush(Color.FromRgb(25, 53, 61)) : Brushes.Transparent;
            NeutralCalibrationCard.Background = neutral ? new SolidColorBrush(Color.FromRgb(25, 53, 61)) : Brushes.Transparent;
            MaximumCalibrationCard.Background = maximum ? new SolidColorBrush(Color.FromRgb(25, 53, 61)) : Brushes.Transparent;
            SelectMinimumButton.Content = minimum ? "Termina selezione" : "Seleziona minimo";
            SelectNeutralButton.Content = neutral ? "Termina selezione" : "Seleziona neutro";
            SelectMaximumButton.Content = maximum ? "Termina selezione" : "Seleziona massimo";
            CalibrationSelectionStatusText.Text = selected == CalibrationParameter.None ?
                "Nessun parametro selezionato: premi l'encoder o un pulsante qui sotto." :
                !Plugin.IsConnected ? "Parametro selezionato; collega il dispositivo per muovere i servi." :
                Plugin.CalibrationPreviewAllowed ?
                    "Entrambi i servi seguono l'angolo selezionato e restano in quella posizione." :
                    "In guida: puoi modificare l'angolo; i servi continuano a seguire la telemetria.";
        }

        private void SelectMinimum_Click(object sender, RoutedEventArgs e) => SelectCalibration(CalibrationParameter.Minimum);
        private void SelectNeutral_Click(object sender, RoutedEventArgs e) => SelectCalibration(CalibrationParameter.Neutral);
        private void SelectMaximum_Click(object sender, RoutedEventArgs e) => SelectCalibration(CalibrationParameter.Maximum);

        private void SelectCalibration(CalibrationParameter parameter)
        {
            Plugin.SelectCalibrationParameter(parameter);
            RefreshEncoderValuesAndIndicator();
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_rebindingSettings || !ReferenceEquals(sender, Plugin.Settings)) return;
            if (Plugin.EncoderApplyingChange) return; // The action saves this value once itself.
            if (e.PropertyName == nameof(SbtPluginSettings.MaxMotorSpeed))
                Plugin.SendMaxSpeed();
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void RefreshUserProfileControls()
        {
            _updatingUserProfileUi = true;
            try
            {
                string source = SourceUserProfileBox.SelectedItem as string;
                var names = Plugin.UserProfileNames;
                UserProfileBox.Items.Clear();
                SourceUserProfileBox.Items.Clear();
                foreach (string name in names)
                {
                    UserProfileBox.Items.Add(name);
                    SourceUserProfileBox.Items.Add(name);
                }
                UserProfileBox.SelectedItem = Plugin.ActiveUserProfileName;
                SourceUserProfileBox.SelectedItem = names.Contains(source) ? source : Plugin.ActiveUserProfileName;
                DeleteUserProfileButton.IsEnabled = names.Count > 1;
            }
            finally { _updatingUserProfileUi = false; }
        }

        private void RebindSettings()
        {
            _rebindingSettings = true;
            try
            {
                _boundSettings.PropertyChanged -= Settings_PropertyChanged;
                _boundSettings = Plugin.Settings;
                DataContext = _boundSettings;
                RefreshAutoMaxGMode();
                ServoTestAngleSlider.Value = Math.Max(0, Math.Min(180, _boundSettings.NeutralAngle));
                CategoryBox.SelectedItem = string.IsNullOrEmpty(_boundSettings.ManualCategory)
                    ? "Automatico" : _boundSettings.ManualCategory;
                _boundSettings.PropertyChanged += Settings_PropertyChanged;
                _shownProfile = "";
            }
            finally { _rebindingSettings = false; }
            Refresh(true);
        }

        private async Task RunUserProfileOperationAsync(Func<Task<bool>> operation, string successMessage)
        {
            if (_profileOperationBusy) return;
            _profileOperationBusy = true;
            SettingsRoot.IsEnabled = false;
            try
            {
                if (_saveTimer.IsEnabled) { _saveTimer.Stop(); Plugin.SaveSettings(); }
                if (await operation())
                {
                    RebindSettings();
                    UserProfileMessage.Text = successMessage;
                }
                else UserProfileMessage.Text = "Operazione non riuscita: controlla il profilo selezionato.";
                RefreshUserProfileControls();
            }
            catch (Exception ex)
            {
                UserProfileMessage.Text = "Errore profilo: " + ex.Message;
                if (!ReferenceEquals(_boundSettings, Plugin.Settings)) RebindSettings();
                RefreshUserProfileControls();
            }
            finally
            {
                SettingsRoot.IsEnabled = true;
                _profileOperationBusy = false;
            }
        }

        private async void UserProfile_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady || _updatingUserProfileUi || _profileOperationBusy) return;
            string name = UserProfileBox.SelectedItem as string;
            if (name == null || name == Plugin.ActiveUserProfileName) return;
            await RunUserProfileOperationAsync(() => Plugin.SelectUserProfileAsync(name),
                "Profilo attivo: " + name);
        }

        private async void CreateUserProfile_Click(object sender, RoutedEventArgs e)
        {
            if (_profileOperationBusy) return;
            string name = NewUserProfileNameBox.Text.Trim();
            string source = SourceUserProfileBox.SelectedItem as string;
            if (!Plugin.CreateUserProfile(name, source))
            {
                UserProfileMessage.Text = "Inserisci un nome nuovo (massimo 60 caratteri) e scegli un profilo sorgente.";
                return;
            }
            await RunUserProfileOperationAsync(() => Plugin.SelectUserProfileAsync(name),
                "Creato e attivato: " + name);
            NewUserProfileNameBox.Clear();
        }

        private async void ImportUserProfile_Click(object sender, RoutedEventArgs e)
        {
            string source = SourceUserProfileBox.SelectedItem as string;
            if (source == null || source == Plugin.ActiveUserProfileName)
            {
                UserProfileMessage.Text = "Scegli un profilo sorgente diverso da quello attivo.";
                return;
            }
            await RunUserProfileOperationAsync(() => Plugin.ImportUserProfileAsync(source),
                "Impostazioni importate da: " + source);
        }

        private async void DeleteUserProfile_Click(object sender, RoutedEventArgs e)
        {
            string name = Plugin.ActiveUserProfileName;
            await RunUserProfileOperationAsync(() => Plugin.DeleteUserProfileAsync(name),
                "Profilo eliminato: " + name);
        }

        private void Connect_Click(object sender, RoutedEventArgs e) { Plugin.Connect(); Refresh(true); }
        private void Disconnect_Click(object sender, RoutedEventArgs e) { Plugin.Disconnect(); Refresh(true); }
        private void ApplyCalibration_Click(object sender, RoutedEventArgs e) => Plugin.RequestCalibration();
        private void ApplySpeed_Click(object sender, RoutedEventArgs e) => Plugin.SendMaxSpeed();
        private void TestLeftServo_Click(object sender, RoutedEventArgs e) => StartServoTest(true);
        private void TestRightServo_Click(object sender, RoutedEventArgs e) => StartServoTest(false);
        private void StopServoTest_Click(object sender, RoutedEventArgs e)
        {
            Plugin.StopSingleServoTest();
            Refresh(false);
        }

        private void StartServoTest(bool left)
        {
            if (!Plugin.StartSingleServoTest(left, (float)ServoTestAngleSlider.Value))
                ServoTestStatusText.Text = "Connetti il dispositivo prima della prova";
            else Refresh(false);
        }

        private void TestAbsVibration_Click(object sender, RoutedEventArgs e) =>
            StartVibrationTest(VibrationTestMode.Both);
        private void TestLeftLockVibration_Click(object sender, RoutedEventArgs e) =>
            StartVibrationTest(VibrationTestMode.Left);
        private void TestRightLockVibration_Click(object sender, RoutedEventArgs e) =>
            StartVibrationTest(VibrationTestMode.Right);

        private void StartVibrationTest(VibrationTestMode mode)
        {
            if (!Plugin.StartVibrationTest(mode))
                VibrationCommandText.Text = "Prova disponibile solo con dispositivo connesso e dati di gioco inattivi";
            else Refresh(false);
        }

        private void ServoTestAngle_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (ServoTestAngleText != null)
                ServoTestAngleText.Text = e.NewValue.ToString("0.0", CultureInfo.CurrentCulture) + " °";
            if (!_rebindingSettings) Plugin?.UpdateSingleServoTest((float)e.NewValue);
        }

        private void SwapServos_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady || _rebindingSettings) return;
            Plugin.Settings.SwapLeftRightServos = ((CheckBox)sender).IsChecked == true;
            Plugin.ApplyServoRoutingChange(false);
            Plugin.SaveSettings();
            Refresh(false);
        }
        private void ResetRanges_Click(object sender, RoutedEventArgs e) { Plugin.ResetMinMaxG(); Refresh(true); }

        private void CalibrationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_uiReady || _rebindingSettings) return;
            var slider = (Slider)sender;
            var parameter = CalibrationParameterFor(slider.Tag as string);
            float value = (float)slider.Value;
            var settings = Plugin.Settings;
            switch (slider.Tag as string)
            {
                case nameof(SbtPluginSettings.MinimumAngle): value = Math.Min(value, settings.NeutralAngle); break;
                case nameof(SbtPluginSettings.NeutralAngle):
                    value = Math.Max(settings.MinimumAngle, Math.Min(settings.MaximumAngle, value)); break;
                case nameof(SbtPluginSettings.MaximumAngle): value = Math.Max(value, settings.NeutralAngle); break;
            }
            // Correct only this slider; moving it never commands a motor.
            if (Math.Abs(slider.Value - value) > 0.0001) { slider.Value = value; return; }
            switch (slider.Tag as string)
            {
                case nameof(SbtPluginSettings.MinimumAngle): settings.MinimumAngle = value; break;
                case nameof(SbtPluginSettings.NeutralAngle): settings.NeutralAngle = value; break;
                case nameof(SbtPluginSettings.MaximumAngle): settings.MaximumAngle = value; break;
            }
            Plugin.CalibrationAngleChanged(parameter);
        }

        private static CalibrationParameter CalibrationParameterFor(string name)
        {
            return name == nameof(SbtPluginSettings.MinimumAngle) ? CalibrationParameter.Minimum :
                name == nameof(SbtPluginSettings.NeutralAngle) ? CalibrationParameter.Neutral :
                name == nameof(SbtPluginSettings.MaximumAngle) ? CalibrationParameter.Maximum : CalibrationParameter.None;
        }
        private void InvertedArms_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady || _rebindingSettings) return;
            Plugin.Settings.InvertedArms = ((CheckBox)sender).IsChecked == true;
            Plugin.ApplyServoRoutingChange(true);
            Plugin.SaveSettings();
            Refresh(false);
        }
        private async void ConnectionOption_Changed(object sender, RoutedEventArgs e)
        {
            if (Plugin == null || _rebindingSettings) return;
            var settings = Plugin.Settings;
            bool enabled = ((CheckBox)sender).IsChecked == true;
            settings.SbtEnabled = enabled;
            await Plugin.SetEnabledAsync(enabled);
            if (!ReferenceEquals(settings, Plugin.Settings)) return;
            Plugin.SaveSettings();
            Refresh(true);
        }
        private void AutoConnect_Changed(object sender, RoutedEventArgs e)
        {
            if (Plugin == null || _rebindingSettings) return;
            Plugin.Settings.AutoConnect = ((CheckBox)sender).IsChecked == true;
            Plugin.AutoConnectChanged();
            Plugin.SaveSettings();
            Refresh(true);
        }
        private void ReplayOption_Changed(object sender, RoutedEventArgs e)
        {
            if (Plugin?.Settings == null || _rebindingSettings) return;
            Plugin.Settings.UseReplayTelemetry = ((CheckBox)sender).IsChecked == true;
            Plugin.SaveSettings();
        }

        private void EncoderAudio_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady || _rebindingSettings) return;
            Plugin.Settings.EncoderAudioFeedbackEnabled = ((CheckBox)sender).IsChecked == true;
            Plugin.SaveSettings();
        }
        private void AutoMaxG_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady || _rebindingSettings) return;
            Plugin.Settings.AutoMaxG = ((CheckBox)sender).IsChecked == true;
            Plugin.SaveSettings();
            Refresh(true);
        }

        private void RefreshAutoMaxGMode()
        {
            if (Plugin?.Settings == null || ContinuousAutoGButton == null) return;
            _updatingAutoMaxGUi = true;
            try
            {
                bool stable = Plugin.Settings.AutoMaxGBehavior == AutoMaxGBehavior.StablePerCar;
                ContinuousAutoGButton.IsChecked = !stable;
                StableCarAutoGButton.IsChecked = stable;
            }
            finally { _updatingAutoMaxGUi = false; }
        }

        private void AutoMaxGBehavior_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady || _rebindingSettings || _updatingAutoMaxGUi) return;
            Plugin.Settings.AutoMaxGBehavior = StableCarAutoGButton.IsChecked == true
                ? AutoMaxGBehavior.StablePerCar : AutoMaxGBehavior.Continuous;
            Plugin.SaveSettings();
            Refresh(true);
        }

        private void ResetCarMaxG_Click(object sender, RoutedEventArgs e)
        {
            Plugin.ResetCurrentCarCalibration();
            Refresh(true);
        }
        private void SaveOption_Changed(object sender, RoutedEventArgs e)
        {
            if (Plugin != null && !_rebindingSettings) Plugin.SaveSettings();
        }

        private void VibrationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_uiReady || _rebindingSettings || _saveTimer == null) return;
            _saveTimer.Stop();
            _saveTimer.Start();
        }
        private void Category_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (Plugin == null || _rebindingSettings || CategoryBox.SelectedItem == null) return;
            Plugin.SetManualCategory(CategoryBox.SelectedItem.ToString());
            Refresh(true);
        }

        private void Number_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_rebindingSettings) return;
            var box = (TextBox)sender;
            var parts = box.Tag.ToString().Split('|');
            var property = typeof(SbtPluginSettings).GetProperty(parts[0]);
            if (property == null) return;
            var parameter = CalibrationParameterFor(parts[0]);
            if (!TryFloat(box.Text, out float value))
            {
                BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateTarget();
                return;
            }
            float min = float.Parse(parts[1], CultureInfo.InvariantCulture);
            float max = float.Parse(parts[2], CultureInfo.InvariantCulture);
            value = Math.Max(min, Math.Min(max, value));
            if (parts[0] == "MinimumAngle")
                value = Math.Min(value, Plugin.Settings.NeutralAngle);
            if (parts[0] == "NeutralAngle")
                value = Math.Max(Plugin.Settings.MinimumAngle, Math.Min(Plugin.Settings.MaximumAngle, value));
            if (parts[0] == "MaximumAngle")
                value = Math.Max(value, Plugin.Settings.NeutralAngle);
            property.SetValue(Plugin.Settings, value);
            if (parameter != CalibrationParameter.None) Plugin.CalibrationAngleChanged(parameter);
            BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateTarget();
            Plugin.SaveSettings();
            Refresh(false);
        }

        private static bool TryFloat(string text, out float value)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
                float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private void Profile_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_rebindingSettings || Plugin.Settings.AutoMaxG) return;
            var box = (TextBox)sender;
            var profile = Plugin.ActiveProfile;
            if (profile == null || profile.Category == ProfileResolver.Default) return;
            var parts = box.Tag.ToString().Split('|');
            string key = parts[0] == "parent" ? "" : profile.ClassKey;
            if (parts[0] == "child" && string.IsNullOrEmpty(key)) return;
            if (string.IsNullOrWhiteSpace(box.Text))
                Plugin.SetProfileLimit(profile.Category, key, parts[1], null);
            else if (TryFloat(box.Text, out float value) && value >= 0.1f && value <= 50f)
                Plugin.SetProfileLimit(profile.Category, key, parts[1], value);
            RefreshProfileEditor(true);
        }

        private void Refresh(bool force)
        {
            if (Plugin == null) return;
            RefreshAutoMaxGMode();
            RefreshEncoderIndicator();
            ConnectionText.Text = Plugin.IsConnected ? "Dispositivo connesso" :
                !Plugin.Settings.SbtEnabled ? "Plugin disattivato" :
                Plugin.AutoReconnectPaused ? "Disconnesso manualmente" : "Dispositivo disconnesso";
            ConnectionDot.Foreground = Plugin.IsConnected ? Brushes.LimeGreen : Brushes.Gray;
            PortText.Text = "Porta COM: " + (string.IsNullOrEmpty(Plugin.PortName) ? "non rilevata" : Plugin.PortName);
            ErrorText.Text = Plugin.IsConnected ? "" : Plugin.AutoReconnectPaused
                ? "Premi Connetti per riprendere la connessione automatica." : Plugin.ConnectionError;
            var profile = Plugin.ActiveProfile;
            RawClassText.Text = "Classe AMS2 rilevata: " +
                (string.IsNullOrWhiteSpace(profile?.RawClass) ? "assente" : profile.RawClass);
            CarModelText.Text = "Vettura rilevata: " +
                (Plugin.HasActiveCarIdentity ? Plugin.ActiveCarModel : "assente");
            CategoryText.Text = "Categoria: " + (profile?.Category ?? ProfileResolver.Default);
            AppliedProfileText.Text = "Profilo applicato: " + (profile?.AppliedName ?? ProfileResolver.Default);
            bool stableAuto = Plugin.Settings.AutoMaxG &&
                Plugin.Settings.AutoMaxGBehavior == AutoMaxGBehavior.StablePerCar;
            var learnedCar = Plugin.GetCurrentCarCalibration();
            AutoMaxGStatusText.Text = !Plugin.Settings.AutoMaxG ? "Max G manuali" : stableAuto
                ? !Plugin.HasActiveCarIdentity ? "Vettura non identificata: scala della classe" :
                  learnedCar != null ? "Max G fissi per questa vettura" :
                  $"Apprendimento vettura: {Plugin.CarLearningSamples} campioni validi (minimo 1200, poi verifica stabilità)"
                : Plugin.ObservedSamples < 300 ? "Raccolta dati: " + Plugin.ObservedSamples + "/300 campioni" :
                  "Max G continui attivi per il profilo applicato";
            AutoFilteredPeaksText.Text = stableAuto ? learnedCar != null ?
                "Calibrazione completata e salvata nel profilo utente" : Plugin.CarLearningStatus :
                !Plugin.Settings.AutoMaxG || Plugin.ObservedSamples < 300
                    ? "Picchi filtrati: in attesa di dati sufficienti"
                    : $"Picchi filtrati: Surge {Plugin.AutoSurgePeakG:0.00} G · Sway {Plugin.AutoSwayPeakG:0.00} G · Heave {Plugin.AutoHeavePeakG:0.00} G";
            CarMaxGComparisonText.Text =
                $"Classe (modalità continua): Surge {profile?.SurgeMaxG ?? Plugin.Settings.SurgeMaxG:0.00} G · " +
                $"Sway {profile?.SwayMaxG ?? Plugin.Settings.SwayMaxG:0.00} G · " +
                $"Heave {profile?.HeaveMaxG ?? Plugin.Settings.HeaveMaxG:0.00} G\n" +
                (learnedCar == null ? "Vettura: Max G non ancora appresi" :
                $"Vettura fissa: Surge {learnedCar.SurgeMaxG:0.00} G · Sway {learnedCar.SwayMaxG:0.00} G · Heave {learnedCar.HeaveMaxG:0.00} G");
            ResetCarMaxGButton.IsEnabled = stableAuto && learnedCar != null;
            SurgeScaleText.Text = "Max G applicato: " + (Plugin.IsOnTrack ? Plugin.EffectiveSurgeMaxG :
                profile?.SurgeMaxG ?? Plugin.Settings.SurgeMaxG).ToString("0.##");
            SwayScaleText.Text = "Max G applicato: " + (Plugin.IsOnTrack ? Plugin.EffectiveSwayMaxG :
                profile?.SwayMaxG ?? Plugin.Settings.SwayMaxG).ToString("0.##");
            HeaveScaleText.Text = "Max G applicato: " + (Plugin.IsOnTrack ? Plugin.EffectiveHeaveMaxG :
                profile?.HeaveMaxG ?? Plugin.Settings.HeaveMaxG).ToString("0.##");
            GameStatusText.Text = Plugin.IsOnTrack ? "Dati di gioco attivi" : "In attesa di dati di gioco";
            AbsStatusText.Text = Plugin.IsOnTrack
                ? $"ABS SimHub: {(Plugin.LiveAbsActive ? "attivo" : "non attivo")} · attivazioni: {Plugin.AbsActivationCount}"
                : "In attesa di dati di gioco · attivazioni ABS: " + Plugin.AbsActivationCount;
            FrontLockStatusText.Text = !Plugin.IsOnTrack ? "In attesa di dati di gioco" :
                !Plugin.FrontLockDataAvailable ? "Dati bloccaggio non disponibili in SimHub" :
                $"Bloccaggio anteriore: sinistra {Plugin.LiveFrontLeftLock:0.00} · destra {Plugin.LiveFrontRightLock:0.00} · freno {Plugin.LiveBrake:0.00} · {Plugin.LiveSpeedKmh:0} km/h · attivazioni {Plugin.FrontLockActivationCount}";
            if (Plugin.ActiveVibrationTest != VibrationTestMode.None || Plugin.IsOnTrack)
                VibrationCommandText.Text = Plugin.VibrationCommandStatus;
            else if (!VibrationCommandText.Text.StartsWith("Prova disponibile"))
                VibrationCommandText.Text = Plugin.VibrationCommandStatus;
            bool canTestVibration = Plugin.IsConnected && !Plugin.IsOnTrack;
            TestAbsVibrationButton.IsEnabled = TestLeftLockVibrationButton.IsEnabled =
                TestRightLockVibrationButton.IsEnabled = canTestVibration;
            TelemetryText.Text = Plugin.IsOnTrack
                ? $"Surge {Plugin.LiveSurgeG:0.00} G · Sway {Plugin.LiveSwayG:0.00} G · Heave {Plugin.LiveHeaveG:0.00} G"
                : "Surge — G · Sway — G · Heave — G";
            PeakTelemetryText.Text = "Surge " + FormatPeak(Plugin.SurgeMinG, Plugin.SurgeMaxG) +
                " G · Sway " + FormatPeak(Plugin.SwayMinG, Plugin.SwayMaxG) +
                " G · Heave " + FormatPeak(Plugin.HeaveMinG, Plugin.HeaveMaxG) + " G";
            LeftText.Text = Plugin.IsOnTrack ? $"{Plugin.LiveLeftDegrees:0.0} °" : "— °";
            RightText.Text = Plugin.IsOnTrack ? $"{Plugin.LiveRightDegrees:0.0} °" : "— °";
            LeftBar.Value = Plugin.IsOnTrack ? Plugin.LiveLeftDegrees : 0;
            RightBar.Value = Plugin.IsOnTrack ? Plugin.LiveRightDegrees : 0;
            bool sidesSwapped = Plugin.Settings.SwapLeftRightServos != Plugin.Settings.InvertedArms;
            ServoRoutingText.Text = sidesSwapped
                ? "Canale sinistro → servo destro · canale destro → servo sinistro"
                : "Canale sinistro → servo sinistro · canale destro → servo destro";
            ServoTestStatusText.Text = Plugin.SingleServoTestSide == 1
                ? (sidesSwapped ? "Prova: servo destro" : "Prova: servo sinistro")
                : Plugin.SingleServoTestSide == 2
                    ? (sidesSwapped ? "Prova: servo sinistro" : "Prova: servo destro")
                    : "Prova non attiva";
            SurgeRangeText.Text = "G osservati: " + FormatRange(Plugin.SurgeMinG, Plugin.SurgeMaxG);
            SwayRangeText.Text = "G osservati: " + FormatRange(Plugin.SwayMinG, Plugin.SwayMaxG);
            HeaveRangeText.Text = "G osservati: " + FormatRange(Plugin.HeaveMinG, Plugin.HeaveMaxG);
            RefreshProfileEditor(force);
        }

        private void RefreshProfileEditor(bool force)
        {
            var profile = Plugin.ActiveProfile;
            if (profile == null) return;
            if (Plugin.Settings.AutoMaxG) force = true;
            string signature = profile.Category + "|" + profile.ClassKey;
            if (!force && signature == _shownProfile) return;
            _shownProfile = signature;
            DefaultSurgeBox.Text = Plugin.Settings.SurgeMaxG.ToString("0.##");
            DefaultSwayBox.Text = Plugin.Settings.SwayMaxG.ToString("0.##");
            DefaultHeaveBox.Text = Plugin.Settings.HeaveMaxG.ToString("0.##");
            DefaultSurgeBox.IsEnabled = DefaultSwayBox.IsEnabled = DefaultHeaveBox.IsEnabled = !Plugin.Settings.AutoMaxG;
            bool hasCategory = profile.Category != ProfileResolver.Default;
            bool hasClass = hasCategory && !string.IsNullOrEmpty(profile.ClassKey);
            ParentLabel.Text = hasCategory ? profile.Category + " (padre)" : "Categoria assente";
            ChildLabel.Text = hasClass ? profile.RawClass + " (classe)" : "Classe assente";
            foreach (var box in new[] { ParentSurgeBox, ParentSwayBox, ParentHeaveBox })
                box.IsEnabled = hasCategory && !Plugin.Settings.AutoMaxG;
            foreach (var box in new[] { ChildSurgeBox, ChildSwayBox, ChildHeaveBox })
                box.IsEnabled = hasClass && !Plugin.Settings.AutoMaxG;
            Plugin.GetProfileOverrideSnapshot(profile.Category, profile.ClassKey, out var parent, out var child);
            ParentSurgeBox.Text = FormatNullable(parent?.SurgeMaxG);
            ParentSwayBox.Text = FormatNullable(parent?.SwayMaxG);
            ParentHeaveBox.Text = FormatNullable(parent?.HeaveMaxG);
            ChildSurgeBox.Text = FormatNullable(child?.SurgeMaxG);
            ChildSwayBox.Text = FormatNullable(child?.SwayMaxG);
            ChildHeaveBox.Text = FormatNullable(child?.HeaveMaxG);
        }

        private static string FormatNullable(float? value) => value.HasValue ? value.Value.ToString("0.##") : "";
        private static string FormatRange(float min, float max) =>
            min == float.MaxValue || max == float.MinValue ? "—" : $"{min:0.00} … {max:0.00}";
        private static string FormatPeak(float min, float max) =>
            min == float.MaxValue || max == float.MinValue ? "—" :
            Math.Max(Math.Abs(min), Math.Abs(max)).ToString("0.00", CultureInfo.CurrentCulture);
    }
}
