// See https://aka.ms/new-console-template for more information
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text;
using System.Xml;
using UDP_Relay_Core;

try
{
    //*********************************************************************************************************************
    // Relay Console
    // This is the main code for the UDP relay. It starts the relaying of UDP packets between a client and a server.
    // This version runs as a console application. Either this or the Relay service must run for the application to work.
    //*********************************************************************************************************************

    // Add logging beyond console
    var loggerFactory = LoggerFactory.Create(
        builder => builder
                    .AddFile(options => { options.FileName = "UDP_Relay_Console"; options.Extension = "log"; })
                    .AddDebug()
                    .SetMinimumLevel(LogLevel.Debug)
    );
    var log = loggerFactory.CreateLogger<Program>();
    Logger.AddLogger(log);
    Logger.WriteToConsole = true; // console host: mirror log output to the console window

    // Get settings from XML file
    Logger.Log("UDP Relay Console started");
    RelaySettings settings = RelaySettings.Load(@"Settings_UDP_Relay_Console.xml", "UDP_Relay_Console");
    Logger.LogDebug("Listening Client EndPoint: " + settings.ListeningClient);
    Logger.LogDebug("Sending Client EndPoint: " + settings.SendingClient);
    Logger.LogDebug("Listening Server EndPoint: " + settings.ListeningServer);
    Logger.LogDebug("Sending Server EndPoint: " + settings.SendingServer);
    foreach (string warning in settings.Warnings)
    {
        Logger.LogWarning(warning);
    }

    // Start relaying UDP packets
    Logger.Log("Relaying of UDP packets started");
    UDP_Relay relay = new UDP_Relay();
    relay.RelayFaulted += (_, e) =>
        Logger.Log($"Relay direction {e.LocalEndPoint} -> {e.RelayEndPoint} has stopped; restart the relay.", e.Exception);
    settings.StartRelaying(relay);
    Thread.Sleep(100);
    Console.WriteLine("Press any key to stop relaying");

    Console.ReadKey();    
    relay.StopRelaying();
    Logger.Log("Relaying of UDP packets stopped");

    Console.ReadKey();
    relay.Dispose();
    Logger.LogDebug("Relay disposed");

    Console.ReadKey();
}
catch (Exception ex)
{
    Logger.Log(ex.Message);
    Console.ReadKey();
}