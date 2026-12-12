namespace Papira.Tests;

/// <summary>
/// The tests that feed Papira input written to do harm. Some of them time what they guard against, and
/// some make the decoders allocate hundreds of megabytes before they refuse; run beside each other on a
/// build machine of a few cores, the second slowed the first past its limit. They run on their own, once
/// everything else has finished.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HardeningTestGroup
{
    public const string Name = "Hardening";
}
