using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using SC2APIProtocol;

namespace SC2API_CSharp
{
    public class GameConnection
    {
        ProtobufProxy proxy = new ProtobufProxy();
        string address = "127.0.0.1";

        string starcraftExe;
        string starcraftDir;
        private Process starcraftProcess;

        private const int SwRestore = 9;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        public GameConnection()
        { }

        public void StartSC2Instance(int port)
        {
            ProcessStartInfo processStartInfo = new ProcessStartInfo(starcraftExe);
            processStartInfo.Arguments = String.Format("-listen {0} -port {1} -displayMode 0", address, port);
            processStartInfo.WorkingDirectory = Path.Combine(starcraftDir, "Support64");
            processStartInfo.UseShellExecute = false;
            processStartInfo.WindowStyle = ProcessWindowStyle.Normal;
            starcraftProcess = Process.Start(processStartInfo);
            if (starcraftProcess == null)
                throw new InvalidOperationException("StarCraft II process could not be started.");

            // Windows may leave a child GUI process behind the launcher console.
            // Request foreground activation as soon as its main window exists.
            BringStarCraftToFront(TimeSpan.FromSeconds(12), "startup");
        }

        private void BringStarCraftToFront(TimeSpan timeout, string stage)
        {
            if (!OperatingSystem.IsWindows() || starcraftProcess == null)
                return;

            var deadline = DateTime.UtcNow + timeout;
            IntPtr window = IntPtr.Zero;
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    starcraftProcess.Refresh();
                    if (starcraftProcess.HasExited)
                    {
                        Console.WriteLine("[SC2 Window] StarCraft II exited before its window could be focused.");
                        return;
                    }
                    window = starcraftProcess.MainWindowHandle;
                }
                catch (InvalidOperationException)
                {
                    return;
                }

                if (window != IntPtr.Zero)
                {
                    ShowWindowAsync(window, SwRestore);
                    BringWindowToTop(window);
                    SetForegroundWindow(window);
                    Thread.Sleep(150);
                    if (GetForegroundWindow() == window)
                    {
                        Console.WriteLine($"[SC2 Window] StarCraft II brought to the foreground ({stage}).");
                        return;
                    }
                }

                Thread.Sleep(250);
            }

            Console.WriteLine(window == IntPtr.Zero
                ? "[SC2 Window] StarCraft II main window was not available for foreground activation; use Alt+Tab to locate it."
                : "[SC2 Window] Windows did not grant foreground activation; use Alt+Tab to bring StarCraft II forward.");
        }

        public async Task Connect(int port)
        {

            for (int i = 0; i < 40; i++)
            {
                try
                {
                    await proxy.Connect(address, port);
                    return;
                }
                catch (WebSocketException) { }
                Thread.Sleep(2000);
            }
            throw new Exception("Unable to make a connection.");
        }

        public async Task CreateGame(String mapName, Race opponentRace, Difficulty opponentDifficulty, bool realtime = false)
        {
            RequestCreateGame createGame = new RequestCreateGame();
            createGame.Realtime = realtime;

            string mapPath = Path.Combine(starcraftDir, "Maps", mapName);
            if (!File.Exists(mapPath))
                throw new Exception("Could not find map at " + mapPath);
            createGame.LocalMap = new LocalMap();
            createGame.LocalMap.MapPath = mapPath;

            PlayerSetup player1 = new PlayerSetup();
            createGame.PlayerSetup.Add(player1);
            player1.Type = PlayerType.Participant;

            PlayerSetup player2 = new PlayerSetup();
            createGame.PlayerSetup.Add(player2);
            player2.Race = opponentRace;
            player2.Type = PlayerType.Computer;
            player2.Difficulty = opponentDifficulty;

            Request request = new Request();
            request.CreateGame = createGame;
            Response response = await proxy.SendRequest(request);
        }

        private void readSettings()
        {
            string myDocuments = Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
            string executeInfo = Path.Combine(myDocuments, "Starcraft II", "ExecuteInfo.txt");
            if (File.Exists(executeInfo))
            {
                string[] lines = File.ReadAllLines(executeInfo);
                foreach (string line in lines)
                {
                    string argument = line.Substring(line.IndexOf('=') + 1).Trim();
                    if (line.Trim().StartsWith("executable"))
                    {
                        starcraftExe = argument;
                        starcraftDir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(starcraftExe)));
                    }
                }
            }
            else
                throw new Exception("Unable to find ExecuteInfo.txt at " + executeInfo);
        }

        public async Task<uint> JoinGame(Race race)
        {
            RequestJoinGame joinGame = new RequestJoinGame();
            joinGame.Race = race;

            joinGame.Options = new InterfaceOptions();
            joinGame.Options.Raw = true;
            joinGame.Options.Score = true;

            Request request = new Request();
            request.JoinGame = joinGame;
            Response response = await proxy.SendRequest(request);
            return response.JoinGame.PlayerId;
        }

        public async Task<uint> JoinGameLadder(Race race, int startPort)
        {
            RequestJoinGame joinGame = new RequestJoinGame();
            joinGame.Race = race;

            joinGame.SharedPort = startPort + 1;
            joinGame.ServerPorts = new PortSet();
            joinGame.ServerPorts.GamePort = startPort + 2;
            joinGame.ServerPorts.BasePort = startPort + 3;

            joinGame.ClientPorts.Add(new PortSet());
            joinGame.ClientPorts[0].GamePort = startPort + 4;
            joinGame.ClientPorts[0].BasePort = startPort + 5;

            joinGame.Options = new InterfaceOptions();
            joinGame.Options.Raw = true;
            joinGame.Options.ShowCloaked = true;
            joinGame.Options.Score = true;

            Request request = new Request();
            request.JoinGame = joinGame;

            Response response = await proxy.SendRequest(request);
            return response.JoinGame.PlayerId;
        }

        public async Task<ResponsePing> Ping()
        {
            Request request = new Request();
            request.Ping = new RequestPing();
            Response response = await proxy.SendRequest(request);
            return response.Ping;
        }

        public async Task RequestLeaveGame()
        {
            Request requestLeaveGame = new Request();
            requestLeaveGame.LeaveGame = new RequestLeaveGame();
            await proxy.SendRequest(requestLeaveGame);
        }

        public async Task SendRequest(Request request)
        {
            await proxy.SendRequest(request);
        }

        public async Task<ResponseQuery> SendQuery(RequestQuery query)
        {
            Request request = new Request();
            request.Query = query;
            Response response = await proxy.SendRequest(request);
            return response.Query;
        }

        public async Task Run(Bot bot, uint playerId, string opponentID)
        {
            Request gameInfoReq = new Request();
            gameInfoReq.GameInfo = new RequestGameInfo();

            Response gameInfoResponse = await proxy.SendRequest(gameInfoReq);

            Request gameDataRequest = new Request();
            gameDataRequest.Data = new RequestData();
            gameDataRequest.Data.UnitTypeId = true;
            gameDataRequest.Data.AbilityId = true;
            gameDataRequest.Data.BuffId = true;
            gameDataRequest.Data.EffectId = true;
            gameDataRequest.Data.UpgradeId = true;

            Response dataResponse = await proxy.SendRequest(gameDataRequest);

            ResponsePing pingResponse = await Ping();

            bool start = true;

            while (true)
            {
                Request observationRequest = new Request();
                observationRequest.Observation = new RequestObservation();
                Response response = await proxy.SendRequest(observationRequest);

                ResponseObservation observation = response.Observation;

                if (observation == null)
                {
                    Console.WriteLine($"[SC2Protocol] Terminal observation is null; status={response.Status}; playerId={playerId}.");
                    bot.OnEnd(observation, Result.Unset);
                    break;
                }
                if (response.Status == Status.Ended || response.Status == Status.Quit)
                {
                    var terminalResult = observation.PlayerResult
                        .FirstOrDefault(result => result.PlayerId == playerId)?.Result ?? Result.Unset;
                    var terminalGameLoop = observation.Observation?.GameLoop ?? 0;
                    var playerResults = string.Join(",", observation.PlayerResult
                        .Select(result => $"{result.PlayerId}:{result.Result}"));
                    Console.WriteLine(
                        $"[SC2Protocol] Terminal response before OnFrame; status={response.Status}; " +
                        $"gameLoop={terminalGameLoop}; playerId={playerId}; result={terminalResult}; " +
                        $"playerResults=[{playerResults}].");
                    bot.OnEnd(observation, terminalResult);
                    break;
                }

                if (start)
                {
                    start = false;
                    bot.OnStart(gameInfoResponse.GameInfo, dataResponse.Data, pingResponse, observation, playerId, opponentID);
                }

                IEnumerable<SC2APIProtocol.Action> actions = bot.OnFrame(observation);

                // Local hosts can answer observation-dependent queries with SC2's
                // authoritative Query response. External hosts retain the original
                // Bot contract and use the bot-owned fallback instead.
                if (bot is IQueryTransportBot queryBot && queryBot.UseHostQueryTransport)
                {
                    var query = queryBot.TakeQueryRequest();
                    if (query is not null)
                    {
                        Request queryRequest = new Request();
                        queryRequest.Query = query;
                        var queryResponse = await proxy.SendRequest(queryRequest);
                        queryBot.OnQueryResult(queryResponse?.Query);
                    }
                }

                Request actionRequest = new Request();
                actionRequest.Action = new RequestAction();
                actionRequest.Action.Actions.AddRange(actions);
                if (actionRequest.Action.Actions.Count > 0)
                {
                    var submittedActions = new List<SC2APIProtocol.Action>(actionRequest.Action.Actions);
                    var actionResponse = await proxy.SendRequest(actionRequest);
                    if (bot is IActionResultBot actionResultBot && actionResultBot.UseHostActionResultTransport)
                        actionResultBot.OnActionResult(submittedActions, actionResponse?.Action);
                }

                Request stepRequest = new Request();
                stepRequest.Step = new RequestStep();
                stepRequest.Step.Count = 1;
                await proxy.SendRequest(stepRequest);
            }
        }

        public async Task RunSinglePlayer(
            Bot bot, string map, Race myRace, Race opponentRace,
            Difficulty opponentDifficulty, bool realtime = false)
        {
            readSettings();
            StartSC2Instance(5678);
            await Connect(5678);
            await CreateGame(map, opponentRace, opponentDifficulty, realtime);
            uint playerId = await JoinGame(myRace);
            // CreateGame/JoinGame can switch SC2 from its loading shell into the
            // playable match after the first focus request; activate it again now.
            BringStarCraftToFront(TimeSpan.FromSeconds(8), "match ready");
            await Run(bot, playerId, null);
        }

        public async Task RunLadder(Bot bot, Race myRace, int gamePort, int startPort, String opponentID)
        {
            await Connect(gamePort);
            uint playerId = await JoinGameLadder(myRace, startPort);
            await Run(bot, playerId, opponentID);
        }

        public async Task RunLadder(Bot bot, Race myRace, string[] args)
        {
            CLArgs clargs = new CLArgs(args);
            await RunLadder(bot, myRace, clargs.GamePort, clargs.StartPort, clargs.OpponentID);
        }
    }
}
