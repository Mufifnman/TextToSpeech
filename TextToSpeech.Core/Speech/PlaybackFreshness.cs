using System.Threading;

namespace TextToSpeech.Speech
{
    /// <summary>
    /// Decides whether a sentence about to be spoken is a "fresh start": nothing has played for a few seconds, or what
    /// was playing was cut off (a click on a word, Skip, Back). A fresh start is cut into a small first piece so audio
    /// begins sooner. A sentence that follows one that finished by itself is not fresh, because look-ahead prepared it.
    /// </summary>
    public sealed class PlaybackFreshness
    {
        public const long QuietMs = 3000;

        private long lastEndMs;   // clock reading when audio last finished by itself; 0 = never or cut off

        /// <summary>Call when a spoken sentence ends. <paramref name="cutOff"/> is true when it was cancelled before its end.</summary>
        public void Ended(bool cutOff, long nowMs) => Volatile.Write(ref lastEndMs, cutOff ? 0 : Math.Max(1, nowMs));

        public bool IsFresh(long nowMs)
        {
            long last = Volatile.Read(ref lastEndMs);
            return last == 0 || nowMs - last > QuietMs;
        }
    }
}
