using System;
using CLSR.Online;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CLSR.Rooms
{
    public static class Program
    {
        /// <summary>A setting is wrong: hosts should not start the program again and again.</summary>
        private const int NotStarted = 4;

        public static int Main(string[] args)
        {
            try
            {
                RoomOptions options = RoomOptions.FromEnvironment();
                if (args.Length > 0) return Operator.Run(args, options);
                Serve(options);
                return 0;
            }
            catch (BadSettingException problem)
            {
                Console.Error.WriteLine("CLSR rooms did not start: " + problem.Message);
                return NotStarted;
            }
        }

        private static void Serve(RoomOptions options)
        {
            var board = new GameBoard(options.Board);
            var secrets = new Secrets(options.DataKey);
            using IRoomStore store = options.Volatile ? new VolatileStore() : new SqliteStore(options.StorePath, secrets, options.MaxStoreMegabytes, serve: true);
            var services = new RoomServices { Options = options, Board = board, Store = store, Secrets = secrets, Clock = new Clock(store.LastSeen) };

            // Nothing is read from a settings file or the command line; the empty builder has no defaults to surprise us.
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = Array.Empty<string>(), EnvironmentName = Environments.Production });
            builder.Configuration.Sources.Clear();
            // UseUrls needs a writable provider after the default sources are removed.
            builder.Configuration.AddInMemoryCollection();
            builder.Logging.ClearProviders();
            builder.Logging.AddSimpleConsole(format => { format.SingleLine = true; format.TimestampFormat = "yyyy-MM-dd HH:mm:ss "; format.UseUtcTimestamp = true; });
            builder.Logging.SetMinimumLevel(LogLevel.Warning).AddFilter("CLSR", LogLevel.Information); // the web server's own lines can hold addresses
            builder.WebHost.UseUrls(options.Listen).ConfigureKestrel(server =>
            {
                server.AddServerHeader = false;
                server.Limits.MaxRequestBodySize = RoomProtocol.MaxRequestBytes;
                server.Limits.MaxRequestHeadersTotalSize = 16384;
                server.Limits.MaxRequestLineSize = 1024;
                server.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
                server.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(75);
            });
            builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(20));
            builder.Services.AddSingleton(services).AddSingleton(options).AddSingleton(new SupportClient(options));
            IObjectStore target = !options.Recording ? null : options.LocalSink != null ? new LocalObjectStore(options.LocalSink) : new S3ObjectStore(options);
            builder.Services.AddSingleton<RoomRegistry>();
            builder.Services.AddSingleton(p => new DeliveryWorker(services, p.GetRequiredService<RoomRegistry>(), target, p.GetRequiredService<ILogger<DeliveryWorker>>()));
            builder.Services.AddHostedService(p => p.GetRequiredService<RoomRegistry>());
            builder.Services.AddHostedService(p => p.GetRequiredService<DeliveryWorker>());
            builder.Services.AddSingleton<RoomApi>();

            WebApplication app = builder.Build();
            RoomApi api = app.Services.GetRequiredService<RoomApi>();
            app.Services.GetRequiredService<RoomRegistry>().Recover();
            app.Run((RequestDelegate)api.Handle);
            app.Logger.LogInformation("CLSR rooms ready: board {Board}, profile {Profile}, recording {Recording}, store {Store}, support {Support}.", options.Board, options.Profile, options.Recording ? "on" : "off",
                options.Volatile ? "volatile (rooms end with this process)" : "durable", options.AiEnabled ? options.AiProvider : "off");
            app.Run();
        }
    }
}
