if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("SingularityBot local development host");
    Console.WriteLine("No arguments: launch local single-player mode.");
    Console.WriteLine("This host targets the bot's .NET 10 runtime and leaves the protected ladder Runner unchanged.");
    return;
}

global::SingularityBot.Program.Run(args);
