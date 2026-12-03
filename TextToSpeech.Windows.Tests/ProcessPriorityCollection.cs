using Xunit;

namespace TextToSpeech.Windows.Tests;

/// <summary>Tests that change or depend on this process's priority and power throttling (Efficiency Mode) never run side by side.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessPriorityCollection
{
    public const string Name = "Process priority";
}
