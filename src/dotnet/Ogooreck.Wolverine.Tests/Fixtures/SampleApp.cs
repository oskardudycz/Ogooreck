using Ogooreck.API;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Transports.SharedMemory;

namespace Ogooreck.Wolverine.Tests.Fixtures;

public sealed class SampleApp: ISpecificationPlugin
{
    private SpecificationPluginRegistration? registration;

    public IServiceProvider Services => (registration ?? throw new InvalidOperationException("The host has not started.")).AppServices;

    public void Register(SpecificationPluginRegistration pluginRegistration)
    {
        registration = pluginRegistration;
        pluginRegistration.Services(services =>
        {
            PublishedMessagesMiddleware.RegisterIn(services);
            services.ConfigureWolverine(options =>
            {
                options.Discovery.IncludeType(typeof(ShipOnOrderPlaced));
                options.Discovery.IncludeType(typeof(FailingShipmentHandlers));
                options.Discovery.IncludeType(typeof(LongShipmentHandlers));
                options.OnException<WarehouseClosed>().RequeueIndefinitely();
                options.PublishMessage<ExternalNotice>().ToSharedMemoryTopic("notices");
            });
        });
    }
}
