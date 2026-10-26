using KOpt.TimerService;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "K-OPT Timer Resolution";
});
builder.Services.AddHostedService<TimerResolutionWorker>();
await builder.Build().RunAsync();
