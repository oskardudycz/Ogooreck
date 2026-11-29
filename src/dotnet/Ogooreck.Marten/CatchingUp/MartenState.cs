using JasperFx.Events;
using JasperFx.Events.Daemon;

namespace Ogooreck.Marten;

internal sealed class MartenState
{
    private readonly Lock gate = new();
    private readonly Dictionary<long, IEvent> appended = [];
    private readonly List<DeadLetterEvent> deadLetters = [];
    private int reportedDeadLetters;
    private long highest;

    public long Highest
    {
        get
        {
            lock (gate)
                return highest;
        }
    }

    public void Appended(IEvent @event)
    {
        lock (gate)
        {
            appended[@event.Sequence] = @event;
            highest = Math.Max(highest, @event.Sequence);
        }
    }

    public IEvent EventAt(long sequence)
    {
        lock (gate)
            return appended[sequence];
    }

    public void DeadLettered(DeadLetterEvent deadLetter)
    {
        lock (gate)
            deadLetters.Add(deadLetter);
    }

    public DeadLetterEvent[] TakeDeadLetters()
    {
        lock (gate)
        {
            var taken = deadLetters.Skip(reportedDeadLetters).ToArray();
            reportedDeadLetters = deadLetters.Count;
            return taken;
        }
    }
}
