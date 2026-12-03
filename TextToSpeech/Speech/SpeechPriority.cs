using System.Runtime.InteropServices;

namespace TextToSpeech.Speech
{
    /// <summary>
    /// Keeps speech generation at full speed when Windows (or a vendor power tool) puts the app in Efficiency Mode.
    ///
    /// Efficiency Mode is two settings on the process: idle priority, and "EcoQoS" power throttling, which on hybrid CPUs
    /// (performance plus efficiency cores, such as a 12th gen Intel) moves the work onto the slow cores at low clocks.
    /// A tray app with no visible window is a typical target. Measured on Kevin's i9-12900H: Kokoro took several times
    /// longer per sentence in Efficiency Mode, so the first word came late and look-ahead fell behind between sentences.
    ///
    /// Microsoft's guidance is that audio and other latency-sensitive work opts out explicitly, which is what this does.
    /// It is called right before each piece of speech is generated, because whatever applied Efficiency Mode can apply
    /// it again later; the calls cost microseconds. Nothing is changed while the app is idle.
    /// </summary>
    internal static class SpeechPriority
    {
        private const int ProcessPowerThrottling = 4;   // PROCESS_INFORMATION_CLASS.ProcessPowerThrottling
        private const uint ExecutionSpeed = 0x1;        // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
        private const uint CurrentVersion = 1;          // PROCESS_POWER_THROTTLING_CURRENT_VERSION
        private const uint IdlePriorityClass = 0x40, NormalPriorityClass = 0x20;

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerThrottlingState
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessInformation(IntPtr process, int infoClass, ref PowerThrottlingState info, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottlingState info, int size);

        [DllImport("kernel32.dll")]
        private static extern uint GetPriorityClass(IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

        /// <summary>True when the process is throttled now: idle priority, or EcoQoS explicitly on.</summary>
        public static bool IsThrottled()
        {
            try
            {
                IntPtr self = GetCurrentProcess();
                if (GetPriorityClass(self) == IdlePriorityClass) return true;
                return TryReadThrottling(self, out var state)
                    && (state.ControlMask & ExecutionSpeed) != 0 && (state.StateMask & ExecutionSpeed) != 0;
            }
            catch (Exception)
            {
                return false;   // the call is missing on this Windows: nothing to undo
            }
        }

        /// <summary>
        /// True when the explicit opt-out is not in place yet. Besides an explicit Efficiency Mode, this covers the
        /// default "system managed" state (control bit clear), in which Windows may apply EcoQoS by its own heuristics
        /// to a background or windowless process, and a Windows that cannot report the state.
        /// </summary>
        private static bool NeedsOptOut(IntPtr self) =>
            GetPriorityClass(self) == IdlePriorityClass
            || !TryReadThrottling(self, out var state)
            || (state.ControlMask & ExecutionSpeed) == 0
            || (state.StateMask & ExecutionSpeed) != 0;

        private static bool TryReadThrottling(IntPtr self, out PowerThrottlingState state)
        {
            state = new PowerThrottlingState { Version = CurrentVersion };
            return GetProcessInformation(self, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
        }

        /// <summary>
        /// Makes sure speech runs at full speed: idle priority goes back to normal (a deliberate Below Normal is left
        /// alone, it is not part of Efficiency Mode), and power throttling is explicitly opted out of, so Windows keeps the
        /// work on fast cores at full clock. Cheap when already done. Returns true only when Efficiency Mode was on and
        /// is now off (for the log); a failed call returns false and is simply tried again next time.
        /// </summary>
        public static bool EnsureFullSpeed()
        {
            try
            {
                IntPtr self = GetCurrentProcess();
                if (!NeedsOptOut(self)) return false;
                bool wasThrottled = IsThrottled();
                if (GetPriorityClass(self) == IdlePriorityClass)
                {
                    SetPriorityClass(self, NormalPriorityClass);
                }
                var state = new PowerThrottlingState { Version = CurrentVersion, ControlMask = ExecutionSpeed, StateMask = 0 };
                SetProcessInformation(self, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
                return wasThrottled && !IsThrottled();
            }
            catch (Exception)
            {
                return false;
            }
        }
        /// <summary>For the benchmark only: puts this process in Efficiency Mode the way Task Manager does.</summary>
        internal static void EnterEfficiencyModeForBenchmark()
        {
            IntPtr self = GetCurrentProcess();
            SetPriorityClass(self, IdlePriorityClass);
            var state = new PowerThrottlingState { Version = CurrentVersion, ControlMask = ExecutionSpeed, StateMask = ExecutionSpeed };
            SetProcessInformation(self, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
        }
    }
}
