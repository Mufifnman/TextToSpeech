namespace TextToSpeech.Api.Arbitration
{
    /// <summary>The arbitration part of the API: agents, whose turn it is, and the reading policy. Call on the UI thread.</summary>
    public interface IArbiterHost
    {
        Task<ArbiterStatus> RegisterAsync(AgentRef agent);
        Task<ArbiterStatus> UnregisterAsync(string agentId);
        Task<ArbiterStatus> GetArbiterAsync();

        /// <summary>The user is in this agent's window (a client-side signal such as a prompt being submitted).</summary>
        Task<ArbiterStatus> FocusAsync(AgentRef agent);

        /// <summary>The user submitted a prompt in this agent's window: it is focused, and (by policy) its waiting text is dropped as stale.</summary>
        Task<ArbiterStatus> PromptAsync(AgentRef agent);

        Task<PolicyResponse> GetPolicyAsync();

        /// <summary>Silences agents for some minutes. Agents may only make the policy stricter, never looser.</summary>
        Task<PolicyResponse> MuteAsync(int minutes);
    }

    /// <summary>The read-later inbox and "skip quiet hours for now". Call on the UI thread.</summary>
    public interface IInboxHost
    {
        Task<InboxResponse> GetInboxAsync();

        /// <summary>Removes one item (dismissed, or its sender saw it was answered). Not found is an error.</summary>
        Task<InboxResponse> RemoveInboxAsync(string id);

        Task<InboxResponse> ClearInboxAsync();

        /// <summary>Reads one item now (the user asked), or every item oldest first when <paramref name="id"/> is null. Played items leave the inbox.</summary>
        Task<InboxPlayResponse> PlayInboxAsync(string? id);

        /// <summary>Quiet hours stop applying until they would normally end, or until resumed.</summary>
        Task<PolicyResponse> SkipQuietHoursAsync();

        Task<PolicyResponse> ResumeQuietHoursAsync();
    }

    /// <summary>Facts about the machine the policy and focus tracking need. The app implements it with Windows APIs.</summary>
    public interface IEnvironmentProbe
    {
        /// <summary>True for headphones or a headset as the default output, false for speakers, null when unknown.</summary>
        bool? HeadphonesConnected();

        /// <summary>Process id and title of the window the user is in, or null.</summary>
        (int Pid, string Title)? ForegroundWindow();

        /// <summary>Is <paramref name="ancestorPid"/> the process <paramref name="pid"/> itself or one of its parents?</summary>
        bool IsAncestor(int ancestorPid, int pid);

        /// <summary>Brings the window that hosts this process to the front. False when there is none or Windows refused.</summary>
        bool BringToFront(int pid);

        DateTimeOffset Now { get; }
    }
}
