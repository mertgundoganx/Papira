using Papira.Svg;

namespace Papira;

public sealed partial class HtmlOptions
{
    /// <summary>
    /// How much memory the pictures decoded side by side may hold between them. A picture that needs
    /// more than this on its own is still decoded, but alone.
    /// </summary>
    private const long DecodeBudget = 256L * 1024 * 1024;

    /// <summary>How many pictures are read and decoded at once, however many processors there are.</summary>
    private const int MaxConcurrentDecodes = 8;

    /// <summary>
    /// Reads and decodes the pictures a document shows before it is laid out, several at a time: a page
    /// of photographs used to wait for each in turn. What is found is kept as if each had been asked for,
    /// so the layout that follows asks in its own order and the file comes out the same, byte for byte,
    /// whichever finished first.
    /// </summary>
    /// <remarks>
    /// A picture that cannot be read at all is left out as before. One whose reading fails in a way this
    /// does not expect is not kept, so that it is read again where the layout asks for it and fails there
    /// exactly as it always has.
    /// </remarks>
    internal void Preload(IEnumerable<string> sources)
    {
        var wanted = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            if (seen.Add(source) && !_resources.ContainsKey(source) && !_loaded.ContainsKey(source) && !_loaded.ContainsKey("svg:" + source))
                wanted.Add(source);
        }

        // One picture is read where it is drawn, as it always was; there is nothing to do beside it.
        if (wanted.Count < 2)
            return;

        var drawings = new SvgImage?[wanted.Count];
        var images = new Image?[wanted.Count];
        var read = new bool[wanted.Count];
        var gate = new DecodeGate(DecodeBudget);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, MaxConcurrentDecodes) };

        Parallel.For(0, wanted.Count, parallel, i =>
        {
            try
            {
                drawings[i] = ReadSvg(wanted[i]);
                images[i] = drawings[i] == null ? ReadImage(wanted[i], gate) : null;
                read[i] = true;
            }
            catch (Exception)
            {
                // Whatever it was is met again, and reported as before, where the layout asks for the picture.
            }
        });

        for (var i = 0; i < wanted.Count; i++)
        {
            if (!read[i])
                continue;

            _loaded["svg:" + wanted[i]] = drawings[i];
            if (drawings[i] == null)
                _loaded[wanted[i]] = images[i];
        }
    }

    /// <summary>
    /// Lets pictures be decoded side by side while what they hold between them stays within a budget.
    /// A picture asks for what decoding it will take; one that asks for more than the whole budget is
    /// given all of it, and so is decoded alone rather than never.
    /// </summary>
    internal sealed class DecodeGate(long budget)
    {
        private readonly object _lock = new();
        private readonly long _budget = budget;
        private long _available = budget;

        public long Enter(long cost)
        {
            var amount = Math.Clamp(cost, 0, _budget);
            lock (_lock)
            {
                while (_available < amount)
                    Monitor.Wait(_lock);

                _available -= amount;
            }

            return amount;
        }

        public void Exit(long amount)
        {
            lock (_lock)
            {
                _available += amount;
                Monitor.PulseAll(_lock);
            }
        }
    }
}
