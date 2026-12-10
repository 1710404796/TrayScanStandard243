global using LanguageExt;
global using static LanguageExt.Prelude;
using LinxUniverse.Auth;
using LinxUniverse.CST;
using LinxUniverse.DI;
using LinxUniverse.ProcessManager;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Quartz;
using Serilog;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using TrayScanStandard.Data;
using TrayScanStandard.Jobs;
using TrayScanStandard.Mediator.Behaviors;
using TrayScanStandard.Service;
using TrayScanStandard.View;
using TrayScanStandard.View.CZPallet;
using TrayScanStandard.ViewModel;
using TrayScanStandard.ViewModel.CZPallet;
using VMWebAIClient;

namespace TrayScanStandard
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public IHost Host
        {
            get;
        }

        public static T GetService<T>()
            where T : class
        {

            System.Diagnostics.Debug.WriteLine("----------------------------");
            System.Diagnostics.Debug.WriteLine(typeof(T).ToString());
            //var a = typeof(T);
            if ((App.Current as App)!.Host.Services.GetService(typeof(T)) is not T service)
            {
                throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
            }

            return service;
        }

        public App()
        {
            Environment.CurrentDirectory = AppContext.BaseDirectory;
            string MName = System.Diagnostics.Process.GetCurrentProcess().MainModule.ModuleName;
            string PName = System.IO.Path.GetFileNameWithoutExtension(MName);
            System.Diagnostics.Process[] myProcess = System.Diagnostics.Process.GetProcessesByName(PName);

            if (myProcess.Length > 1)
            {
                MessageBox.Show("本程序一次只能运行一个实例！", "提示");
                Application.Current.Shutdown();
                return;
            }


            //Bitmap bitmap = new Bitmap(@"D:\testImg\20250911202510-800_0_0.png");
            //Bitmap bitmap1 = new Bitmap(@"D:\testImg\right.png");
            //Bitmap bitmap2 = new Bitmap(@"D:\testImg\20251217195709-132_0_0.png");
            MainStorage.Init();
            var communicationState = new CommunicationState(MainStorage.ActiveCommunication.Mode);
            var httpSettings = new Apis.Wcs.HttpListenerSettings(MainStorage.ActiveCommunication.HttpPort);
            //if (MainStorage.Saves.Stage == null)
            //{
            //    MainStorage.Saves.Stage = new();
            //    MainStorage.SaveManager.Save();
            //}
            //DB.Database.Migrate();
            Host = Microsoft.Extensions.Hosting.Host.
                     CreateDefaultBuilder().        // 加载配置文件和设置默认值
                     UseContentRoot(AppContext.BaseDirectory).
                     ConfigureServices((context, services) =>
                     {
                         //services.AddSingleton<ServoManagerViewModel>();
                         //services.AddTransient<ServoManagerView>();


                         services.AddQuartz(config =>
                         {
                             JobKey jobKey = JobKey.Create(nameof(DailyJobs));
                             config.AddJob<DailyJobs>(jobKey).AddTrigger(trigger =>
                             {
                                 trigger.ForJob(jobKey).WithCronSchedule("0 10 0 * * ?");
                             });

                             JobKey jobKey1 = JobKey.Create(nameof(HourJobs));
                             config.AddJob<HourJobs>(jobKey1).AddTrigger(trigger =>
                             {
                                 trigger.ForJob(jobKey1).WithCronSchedule("0 10 * * * ?");
                             });

                         });


                         services.AddQuartzHostedService(config =>
                         {
                             config.WaitForJobsToComplete = true;
                         });

                         //services.AddSingleton<LinxAuthenticationStateProvider, StandLinxAuthenticationStateProvider<LinxUser>>();
                         services.AddSingleton<LinxAuthenticationStateProvider, TrayScanAuthenticationStateProvider>();

                         services.AddAuth<LinxUser>();

                         services.AddSingleton<MainViewModel>();
                         services.AddTransient<MainWindow>();

                         services.AddTransient<PalletLogViewModel>();
                         services.AddTransient<PalletLogView>();

                         services.AddSingleton<SettingViewModel>();
                         services.AddTransient<SettingView>();

                         services.AddTransient<UserManagerViewModel>();
                         services.AddTransient<UserManagerView>();

                         services.AddSingleton<BatteryManagerViewModel>();
                         services.AddTransient<BatteryManager>();

                         services.AddTransient<WCSLogViewModel>();
                         
                         services.AddTransient<LightManagerView>();
                         services.AddTransient<LightManagerViewModel>();


                         services.AddTransient<ImageDisplayView>();
                         services.AddSingleton<ImageDisplayViewModel>();

                         services.AddTransient<AllBcrListView>();
                         services.AddTransient<YWStageView>();


                         services.AddTransient<LogDashBoardView>();
                         services.AddTransient<OperationLogView>();
                         services.AddTransient<OperationLogViewModel>();

                         services.AddSingleton<OperationLogStore>();
                         services.AddSingleton<RichTextBox>();
                         services.AddSingleton<CacheService>();

                         services.AddSingleton<ScanCameraService>();

                         services.AddSingleton(MainStorage.ActiveCommunication);
                         services.AddSingleton(communicationState);
                         services.AddSingleton(httpSettings);
                         services.AddSingleton<CommunicationRuntime>();
                         services.AddHostedService(provider => provider.GetRequiredService<CommunicationRuntime>());

                         services.AddCstService();


                         services.AddVMWebAIClient(client =>
                         {
                             client.BaseAddress = new Uri("http://localhost:54567/");
                             // other HttpClient configuration
                         });
                         services.AddDbContext<LinxUserDBContext<LinxUser>, LinxContext>(option =>
                         {
                             option.UseSqlite(context.Configuration.GetConnectionString("LinxContextConnectionSqlite"));
                         }, ServiceLifetime.Transient, ServiceLifetime.Transient);


                         services.AddMediatR(cfg =>
                         {
                             cfg.RegisterServicesFromAssemblyContaining<App>();

                         });

                         services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
                         //services.AddSwaggerGen(
                         //);

                     })
                     .ConfigureLogging(logging =>
                     {
                         logging.ClearProviders();
                         logging.AddSerilog(dispose: true);
                         //logging.AddConsole();
                         //logging.AddDebug();
                     })
                     .ConfigureWebHostDefaults(webHostBuilder =>
                     {

                         webHostBuilder.UseStartup<Startup>();
                         webHostBuilder.ConfigureKestrel((context, options) =>
                         {
                             httpSettings.Configure(options);
                             // Handle requests up to 50 MB
                             options.Limits.MaxRequestBodySize = 16_000_000_000_000_000;
                             options.Limits.KeepAliveTimeout = TimeSpan.FromHours(10);
                         });

                     })
                     .ConfigureServices(services =>
                     {
                         services.Configure<FormOptions>(options =>
                         {
                             // Set the limit to 256 MB
                             options.MultipartBodyLengthLimit = 2684354560;
                         });
                     })
                     .
                     Build();
            InitContext();
            //Host.UseSwagger();
            //Host.UseSwaggerUI(options => {
            //    options.SwaggerEndpoint("/swagger/v1/swagger.json", "My API V1");
            //    options.RoutePrefix = string.Empty;
            //});
            RichTextBox aa = GetService<RichTextBox>();
            aa.IsReadOnly = true;
            aa.Background = System.Windows.Media.Brushes.Black;
            aa.TextChanged += Aa_TextChanged;

            Log.Logger = new LoggerConfiguration()
              .MinimumLevel.Debug()
              .MinimumLevel.Override("System.Net.Http.HttpClient", Serilog.Events.LogEventLevel.Warning)
                                .MinimumLevel.Override("Quartz", Serilog.Events.LogEventLevel.Information)
                                .MinimumLevel.Override("Microsoft.Extensions.Http", Serilog.Events.LogEventLevel.Information)
              // 软件名字
              .WriteTo.File("logs/TrayScanStandard.NET.log", rollingInterval: RollingInterval.Day,
              outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{Level}] |{SourceContext}.{Method}| - {Message}{NewLine}{Exception}")
              .WriteTo.RichTextBox(GetService<RichTextBox>()).Enrich.FromLogContext()
              .CreateLogger();


            var logger = Host.Services.GetRequiredService<ILogger<App>>();
            _shutdown = new ShutdownCoordinator(
                async token =>
                {
                    Host.Services.GetRequiredService<CacheService>().Stop();
                    Host.Services.GetRequiredService<ScanCameraService>().Stop();
                    await Host.StopAsync(token).ConfigureAwait(false);
                },
                () => Host.Dispose(),
                () => manager?.Dispose(),
                error => System.Diagnostics.Trace.WriteLine($"关闭程序清理异常: {error}"));
            var lifetime = Host.Services.GetRequiredService<IHostApplicationLifetime>();
            lifetime.ApplicationStarted.Register(() => { httpSettings.MarkStarted(); communicationState.SetHttp(true); });
            lifetime.ApplicationStopping.Register(() => { httpSettings.MarkStopped(); communicationState.SetHttp(false); });
            logger.LogInformation("Host created.");

            manager = ProcessManagerFactory.Create();
            var config = ProcessManagerFactory.CreateProcessConfig(
                id: "vmapi",
                name: "vm算法api",
                executablePath: System.IO.Path.Combine(AppContext.BaseDirectory, @"vmapi\LinxUniverse.VM.Webapi.exe"),
                autoStart: false
            );

            // 用系统指令启动@"vmapi\LinxUniverse.VM.Webapi.exe"



            if (!manager.RegisterProcess(config) || !manager.StartProcessAsync("vmapi").GetAwaiter().GetResult())
                throw new InvalidOperationException("无法启动VM算法服务，请检查vmapi目录及运行环境。");
            VmApiStartup.WaitUntilReadyAsync(new Uri("http://localhost:54567/"), TimeSpan.FromSeconds(30))
                .GetAwaiter().GetResult();
            Host.Start();
        }
        static ProcessManager manager;
        private static void InitContext()
        {
            LinxContext DB = GetService<LinxContext>();
            // DB.Database.EnsureCreated();
            DB.Database.Migrate();
            //
            //foreach (var batteryInfo in DB.BatteryInfos.ToList())
            //{
            //    batteryInfo.Param = new();
            //}

            //DB.SaveChanges();
        }
        private void Aa_TextChanged(object sender, TextChangedEventArgs e)
        {
            var rb = (sender as RichTextBox);
            if (e.Changes.First().AddedLength < 5) return;
            var MaxLines = 100;
            //rb.Document.Blocks.LastBlock.
            // 获得rb的行数
            EndBlock(rb);
            var lines = rb.Document.Blocks.Count;
            if (lines > MaxLines)
            {
                // 获得第一行的TextPointer
                // var start = rb.Document.Blocks.FirstBlock.ContentStart;
                // 删除第一行到第MaxLines行
                rb.Document.Blocks.Remove(rb.Document.Blocks.FirstBlock);
            }
            //if (rb.)
        }
        private void EndBlock(RichTextBox richTextBox)
        {
            var paragraph = new Paragraph();
            richTextBox.Document.Blocks.Add(paragraph);
            richTextBox.CaretPosition = paragraph.ContentEnd;
            richTextBox.ScrollToEnd();
            //  richTextBox.Document.Blocks.Remove(paragraph);
            //var position = richTextBox.CaretPosition.GetLineStartPosition(-1);
            //if (position != null)
            //{
            //    richTextBox.CaretPosition = position;
            //}
        }

        private ShutdownCoordinator? _shutdown;
        public Task StopServicesAsync() => _shutdown?.StopAsync() ?? Task.CompletedTask;

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                StopServicesAsync().GetAwaiter().GetResult();
            }
            finally { base.OnExit(e); }
        }
    }
    

}
