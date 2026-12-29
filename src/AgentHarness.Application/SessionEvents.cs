using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class SessionEvents(SessionCheckpoint session, IExecutionObserver? observer, IModelProtocol protocol)
{
    internal int Dropped
    {
        get; private set;
    } = session.Current.DroppedEvents;

    internal async ValueTask Observe(Event item)
    {
        if (observer == null)
        {
            return;
        }

        try
        {
            await observer.ObserveAsync(item, session.Token);
        }
        catch (Exception)
        {
            Dropped++;
        }
    }

    internal async ValueTask ToolEvent(string kind, Call call, Output? output = null)
    {
        var item = new Event(session.Current.Request.Id, kind, call.Name)
        {
            Display = ToolNotice.Describe(protocol, call, output)
        };

        await Observe(item);
    }

    internal async ValueTask Emit(string kind, string detail = "")
    {
        await Observe(new(session.Current.Request.Id, kind, detail));
    }
}
