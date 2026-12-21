using Injection;

try
{
    var app = ServerHost.Create(args, Environment.GetEnvironmentVariable("HR_ADMIN_PASSWORD"));
    app.Run();
    return 0;
}
catch (InvalidOperationException e) when (e.Message.StartsWith("First run"))
{
    Console.Error.WriteLine("First run: set HR_ADMIN_PASSWORD (12+ characters) and start again.");
    return 1;
}
