namespace DataStudio.Sample.Fisher;

/// <summary>
/// The throwaway folder the sample writes its demo files into when nothing configured a database (D18's spirit): a new folder under the temporary directory, marked as the sample's own,
/// that the sample removes when it stops and only if the mark is still there. It never deletes a path it did not create.
/// </summary>
internal sealed class SampleFolder
{
    /// <summary>The file that says a folder is the sample's own.</summary>
    internal const string MarkerName = ".data-studio-sample-fisher";

    private SampleFolder(string path) => Path = path;

    /// <summary>The folder's path.</summary>
    public string Path { get; }

    /// <summary>Creates a new, empty, marked folder.</summary>
    public static SampleFolder Create()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "data-studio-sample-fisher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        File.WriteAllText(System.IO.Path.Combine(path, MarkerName), "Created by samples/DataStudio.Sample.Fisher. Removed when it stops.");

        return new SampleFolder(path);
    }

    /// <summary>The loud banner the sample prints, naming the folder.</summary>
    public string Banner() =>
        Environment.NewLine
        + "================================================================================" + Environment.NewLine
        + " Data Studio Fisher sample: no FisherSample:Folder is configured." + Environment.NewLine
        + " It wrote its Fisher stores into a throwaway folder and reads those:" + Environment.NewLine
        + "   " + Path + Environment.NewLine
        + " The folder is removed when the sample stops. Set FisherSample:Folder to read" + Environment.NewLine
        + " the stores in a folder of your own instead; the sample never writes there." + Environment.NewLine
        + "================================================================================" + Environment.NewLine;

    /// <summary>Removes the folder, when it is still the sample's own. Best effort: a file the OS still holds is the OS's to release.</summary>
    public void Remove()
    {
        try
        {
            if (File.Exists(System.IO.Path.Combine(Path, MarkerName)))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine("Data Studio Fisher sample: could not remove " + Path + " (" + exception.Message + ").");
        }
    }
}
