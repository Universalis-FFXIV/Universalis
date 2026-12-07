using MassTransit;
using System.Threading.Tasks;
using Universalis.Application.Realtime.Messages;

namespace Universalis.Application.Realtime.Dispatchers;

public class ItemUpdateDispatcher : IConsumer<ItemUpdate>
{
    private readonly ISocketProcessor _sockets;

    public ItemUpdateDispatcher(ISocketProcessor sockets)
    {
        _sockets = sockets;
    }

    public Task Consume(ConsumeContext<ItemUpdate> context)
    {
        _sockets.Publish(context.Message);
        return Task.CompletedTask;
    }
}
