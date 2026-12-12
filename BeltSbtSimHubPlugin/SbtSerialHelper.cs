using System;
using System.IO.Ports;
using System.Management;
using System.Text;
using System.Threading;

namespace BeltSbtSimHubPlugin
{
    // Manages USB serial communication with the MAIRA SBT device.
    //
    // Adapted from MAIRA's UsbSerialPortHelper, trimmed to only what the
    // SBT SimHub plugin needs:
    //   - COM port scan using WMI Win32_PnPEntity
    //   - Handshake-based device identification
    //   - Open / Close lifecycle; the plugin worker checks port health
    //   - WriteLine for sending firmware commands
    //
    // Serial parameters: 115200 baud, 8N1, no hardware handshake, ASCII, "\n" line terminator.
    internal sealed class SbtSerialHelper : IDisposable
    {
        // Discovery and port state are shared with SimHub's UI/update threads.
        public bool DeviceFound { get { lock (_lock) return _portName != string.Empty; } }
        public bool IsOpen { get { lock (_lock) return _serialPort != null && _serialPort.IsOpen; } }
        public string PortName { get { lock (_lock) return _portName; } }
        public string LastError { get { lock (_lock) return _lastError; } }

        // Raised after an unexpected port loss or write failure.
        // The plugin subscribes to this to reset its connected state.
        public event EventHandler PortClosed;

        private const string HandshakeQuery    = "WHAT ARE YOU?";
        private const string HandshakeResponse = "MAIRA SBT";
        private const int    BaudRate          = 115200;

        private string _portName = string.Empty;
        private string _lastError = "";

        private SerialPort                _serialPort = null;
        private readonly object _scanLock = new object();

        // All access to discovery state and _serialPort is guarded by this lock.
        private readonly object _lock = new object();

        // -----------------------------------------------------------------------
        // FindDevice
        //
        // Scans Win32_PnPEntity COM entries and sends the handshake to each.
        // Stops at the first port that replies with "MAIRA SBT".
        // Safe to call if DeviceFound is already true (returns immediately).
        // -----------------------------------------------------------------------
        public void FindDevice(CancellationToken token)
        {
            // Only the connection worker calls this, and the gate also protects
            // against an accidental second caller. Never hold _lock during WMI.
            lock (_scanLock)
            {
                if (DeviceFound) return;
                lock (_lock) _lastError = "";

                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        "SELECT * FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                    {
                        foreach (ManagementObject device in searcher.Get())
                        {
                            token.ThrowIfCancellationRequested();
                            var name = device["Name"]?.ToString();
                            if (string.IsNullOrEmpty(name)) continue;

                            int startIndex = name.IndexOf("(COM");
                            if (startIndex < 0) continue;
                            int endIndex = name.IndexOf(')', startIndex);
                            if (endIndex < 0) continue;

                            string portName = name.Substring(startIndex + 1, endIndex - startIndex - 1);
                            if (!TryHandshake(portName, token)) continue;

                            token.ThrowIfCancellationRequested();
                            lock (_lock)
                            {
                                if (_serialPort == null) _portName = portName;
                            }
                            SimHub.Logging.Current.Info($"[SbtSerialHelper] MAIRA SBT found on {portName}");
                            return;
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lock (_lock) _lastError = ex.Message;
                }

                lock (_lock)
                {
                    if (_portName == string.Empty && _lastError == "")
                        _lastError = "MAIRA SBT non trovato; verifica il collegamento o una porta COM già occupata.";
                }
            }
        }

        // Opens portName, sends the handshake query, waits 200 ms, checks the response.
        private static bool TryHandshake(string portName, CancellationToken token)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                using (var port = new SerialPort(portName, BaudRate, Parity.None, 8, StopBits.One)
                {
                    Handshake    = Handshake.None,
                    Encoding     = Encoding.ASCII,
                    ReadTimeout  = 500,
                    WriteTimeout = 500,
                    NewLine      = "\n"
                })
                {
                    port.Open();
                    port.DiscardInBuffer();
                    port.DiscardOutBuffer();
                    port.WriteLine(HandshakeQuery);

                    if (token.WaitHandle.WaitOne(200)) token.ThrowIfCancellationRequested();

                    string response = port.ReadExisting()?.Trim() ?? string.Empty;
                    return response.IndexOf(HandshakeResponse, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // Port busy, not present, or wrong device — skip silently.
                return false;
            }
        }

        // -----------------------------------------------------------------------
        // Open
        //
        // Opens the discovered port; the plugin worker checks port health.
        // Returns true on success, false if no device was found or the port
        // could not be opened.
        // -----------------------------------------------------------------------
        public bool Open()
        {
            lock (_lock)
            {
                if (_serialPort != null) return _serialPort.IsOpen;
                if (_portName == string.Empty) return false;

                var port = new SerialPort(_portName, BaudRate, Parity.None, 8, StopBits.One)
                {
                    Handshake    = Handshake.None,
                    Encoding     = Encoding.ASCII,
                    ReadTimeout  = 3000,
                    WriteTimeout = 3000,
                    NewLine      = "\n"
                };

                try
                {
                    port.Open();
                    port.DiscardInBuffer();
                    port.DiscardOutBuffer();
                    _serialPort = port;
                    _lastError = "";
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    port.Dispose();
                    _portName = string.Empty;
                    return false;
                }
            }
        }

        // -----------------------------------------------------------------------
        // Close
        //
        // Closes the port and drops the discovery result, including after USB
        // loss, so the next scan can find a changed COM number.
        // Safe to call multiple times or when already closed.
        // -----------------------------------------------------------------------
        public void Close()
        {
            lock (_lock)
            {
                ClosePortLocked();
            }
        }

        private void ClosePortLocked()
        {
            var port = _serialPort;
            _serialPort = null;
            _portName = string.Empty;
            _lastSentLeftEffectEncoded = _lastSentRightEffectEncoded = -1;
            if (port == null) return;
            try { port.Close(); } catch { }
            try { port.Dispose(); } catch { }
        }

        public void CheckPortHealth()
        {
            bool lost = false;
            lock (_lock)
            {
                if (_serialPort != null && !_serialPort.IsOpen)
                {
                    _lastError = "La porta COM si è chiusa.";
                    ClosePortLocked();
                    lost = true;
                }
            }
            if (lost) PortClosed?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            GC.SuppressFinalize(this);
            Close();
        }

        // -----------------------------------------------------------------------
        // WriteLine
        //
        // Sends text + "\n" to the firmware.
        // Exceptions are logged and swallowed so a write error does not
        // crash the SimHub DataUpdate loop.
        // -----------------------------------------------------------------------
        public void WriteLine(string line)
        {
            bool lost = false;
            lock (_lock)
            {
                if (_serialPort == null || !_serialPort.IsOpen)
                    return;

                try
                {
                    _serialPort.WriteLine(line);
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    SimHub.Logging.Current.Error($"[SbtSerialHelper] Write error: {ex.Message}");
                    ClosePortLocked();
                    lost = true;
                }
            }
            if (lost) PortClosed?.Invoke(this, EventArgs.Empty);
        }

        // -----------------------------------------------------------------------
        // SendInvertedArms
        //
        // Sends the IL / IR command to the firmware to configure whether the
        // two physical arms are swapped.  invertedArms=true → IL0001R0001,
        // false → IL0000R0000.
        // -----------------------------------------------------------------------
        public void SendInvertedArms(bool invertedArms)
        {
            int value = invertedArms ? 1 : 0;
            WriteLine($"IL{value:D4}R{value:D4}");
        }

        // -----------------------------------------------------------------------
        // SendVibrationEffect
        //
        // Sends the EL / ER vibration command to the firmware.
        // Encoding: first 2 digits = frequency (Hz), last 2 digits = amplitude (°).
        // Pass 0/0 to stop vibration.
        // Only sends when the values have changed since the last call.
        // -----------------------------------------------------------------------
        private int _lastSentLeftEffectEncoded  = -1;
        private int _lastSentRightEffectEncoded = -1;

        public void SendVibrationEffect(int leftFreqHz, int leftAmplitudeDeg, int rightFreqHz, int rightAmplitudeDeg)
        {
            leftFreqHz        = leftFreqHz        < 0 ? 0 : (leftFreqHz        > 50 ? 50 : leftFreqHz);
            leftAmplitudeDeg  = leftAmplitudeDeg  < 0 ? 0 : (leftAmplitudeDeg  > 60 ? 60 : leftAmplitudeDeg);
            rightFreqHz       = rightFreqHz       < 0 ? 0 : (rightFreqHz       > 50 ? 50 : rightFreqHz);
            rightAmplitudeDeg = rightAmplitudeDeg < 0 ? 0 : (rightAmplitudeDeg > 60 ? 60 : rightAmplitudeDeg);

            int leftEncoded  = leftFreqHz  * 100 + leftAmplitudeDeg;
            int rightEncoded = rightFreqHz * 100 + rightAmplitudeDeg;

            if (leftEncoded == _lastSentLeftEffectEncoded && rightEncoded == _lastSentRightEffectEncoded)
                return;

            _lastSentLeftEffectEncoded  = leftEncoded;
            _lastSentRightEffectEncoded = rightEncoded;

            WriteLine($"EL{leftEncoded:D4}R{rightEncoded:D4}");
        }

        // Stops any active vibration on the device and resets the cached state.
        public void ResetVibrationState()
        {
            if (_lastSentLeftEffectEncoded != 0 || _lastSentRightEffectEncoded != 0)
            {
                _lastSentLeftEffectEncoded  = 0;
                _lastSentRightEffectEncoded = 0;
                WriteLine("EL0000R0000");
            }
        }

    }
}

