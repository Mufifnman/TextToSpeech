namespace TextToSpeech.Core.Shell
{
    /// <summary>What to do after the second press of the voice reply key.</summary>
    public enum DictationStep
    {
        /// <summary>Keep waiting for the dictated words to arrive in the reply box.</summary>
        Wait,
        /// <summary>The words have arrived and settled: send the reply.</summary>
        Submit,
        /// <summary>Nothing arrived in time: leave the box open for typing or another try.</summary>
        GiveUp,
    }

    /// <summary>
    /// The second press of the voice reply key stops the dictation tool, which then pastes what it heard into the reply
    /// box a moment later. This decides when that has happened: the box text is polled, and once it has changed and stayed
    /// the same for <see cref="Settle"/> the reply is sent. If nothing changes for <see cref="Timeout"/> the words that are
    /// already there are sent, or, if the box is empty, it gives up. No UI and no clock of its own, so it is tested with fake times.
    /// </summary>
    public sealed class DictationSubmitGate
    {
        /// <summary>How long the text must stay the same after it last changed (the paste may arrive in pieces).</summary>
        public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(600);

        /// <summary>How long to wait for any words to arrive at all.</summary>
        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private bool active;
        private DateTimeOffset started;
        private DateTimeOffset lastChange;
        private string lastText = "";
        private bool changed;

        public bool IsActive => active;

        /// <summary>Starts waiting. <paramref name="textNow"/> is what the box holds at the second press.</summary>
        public void Begin(DateTimeOffset now, string? textNow)
        {
            active = true;
            started = now;
            lastChange = now;
            lastText = textNow ?? "";
            changed = false;
        }

        public void Cancel() => active = false;

        /// <summary>Call every little while with the current box text.</summary>
        public DictationStep Poll(DateTimeOffset now, string? text)
        {
            if (!active) return DictationStep.Wait;
            text ??= "";
            if (text != lastText)
            {
                lastText = text;
                lastChange = now;
                changed = true;
            }
            bool hasWords = text.Trim().Length > 0;
            if (hasWords && changed && now - lastChange >= Settle)
            {
                active = false;
                return DictationStep.Submit;
            }
            if (now - started >= Timeout)
            {
                active = false;
                return hasWords ? DictationStep.Submit : DictationStep.GiveUp;
            }
            return DictationStep.Wait;
        }
    }
}
