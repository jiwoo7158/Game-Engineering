using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public sealed class LocalQwenBuildPostprocessor : IPostprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPostprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.StandaloneWindows64)
        {
            return;
        }

        string sourceDirectory = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "AI", "Qwen");
        string[] modelFiles = new string[LocalQwen.ModelFileCount];
        for (int index = 0; index < modelFiles.Length; index++)
        {
            string source = Path.Combine(sourceDirectory, LocalQwen.GetModelFileName(index + 1));
            if (!File.Exists(source))
            {
                throw new BuildFailedException($"Qwen GGUF model file was not found: {source}");
            }

            using FileStream file = File.OpenRead(source);
            if (file.ReadByte() != 'G' || file.ReadByte() != 'G' || file.ReadByte() != 'U' || file.ReadByte() != 'F')
            {
                throw new BuildFailedException($"Invalid Qwen GGUF model file. If cloned from GitHub, run git lfs pull: {source}");
            }

            modelFiles[index] = source;
        }

        string buildDirectory = Path.GetDirectoryName(report.summary.outputPath);
        string destinationDirectory = Path.Combine(buildDirectory, "AI", "Qwen");
        Directory.CreateDirectory(destinationDirectory);
        foreach (string source in modelFiles)
        {
            File.Copy(source, Path.Combine(destinationDirectory, Path.GetFileName(source)), true);
        }
    }
}
