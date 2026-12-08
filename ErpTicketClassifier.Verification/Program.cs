if (args is not ([("detector" or "capstone"), _]))
{
    Console.Error.WriteLine("Uso dalla radice della soluzione: detector|capstone <report.json>");
    return 2;
}

var project = Directory.GetCurrentDirectory();
var report = Path.GetFullPath(args[1]);

if (File.Exists(report))
{
    Console.Error.WriteLine($"Il report esiste già: {report}");
    return 2;
}

return args[0] == "detector"
    ? DetectorEvaluation.Run(project, report)
    : await CapstoneEvaluation.RunAsync(project, report);
