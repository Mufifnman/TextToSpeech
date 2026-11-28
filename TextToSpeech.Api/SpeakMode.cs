namespace TextToSpeech.Api
{
    /// <summary>How a speak request relates to what is already being read. The wire format stays the three strings below.</summary>
    public enum SpeakMode
    {
        /// <summary>Add after the text already waiting (the default).</summary>
        Queue,
        /// <summary>Read this now; the interrupted text stays and resumes afterwards.</summary>
        Interrupt,
        /// <summary>Read only if nothing is playing or waiting; otherwise skip quietly.</summary>
        IfIdle,
    }

    /// <summary>The one place that maps <see cref="SpeakMode"/> to and from the API's strings (exact, lower case; never Enum.ToString).</summary>
    public static class SpeakModes
    {
        public const string QueueWire = "queue";
        public const string InterruptWire = "interrupt";
        public const string IfIdleWire = "if-idle";

        /// <summary>Strict parse for the API edge: null means the default (queue); anything unknown is rejected.</summary>
        public static bool TryParse(string? wire, out SpeakMode mode)
        {
            switch (wire)
            {
                case null:
                case QueueWire: mode = SpeakMode.Queue; return true;
                case InterruptWire: mode = SpeakMode.Interrupt; return true;
                case IfIdleWire: mode = SpeakMode.IfIdle; return true;
                default: mode = SpeakMode.Queue; return false;
            }
        }

        /// <summary>Lenient parse inside the app: an unknown string behaves like queue, as it always did.</summary>
        public static SpeakMode Parse(string? wire) => TryParse(wire, out var mode) ? mode : SpeakMode.Queue;

        public static string ToWire(SpeakMode mode) => mode switch
        {
            SpeakMode.Interrupt => InterruptWire,
            SpeakMode.IfIdle => IfIdleWire,
            _ => QueueWire,
        };
    }
}
