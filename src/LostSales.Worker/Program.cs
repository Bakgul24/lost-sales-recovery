using LostSales.Infrastructure;
using LostSales.Worker;

// dotnet run --project src/LostSales.Worker                      -> nightly schedule
// dotnet run --project src/LostSales.Worker -- --Worker:RunOnce=true  -> single run, then exit
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddLostSales(builder.Configuration);
builder.Services.AddSingleton(builder.Configuration.GetSection("Worker").Get<WorkerOptions>() ?? new WorkerOptions());
builder.Services.AddHostedService<NightlyDetectionWorker>();

builder.Build().Run();
