#if UNITY_EDITOR
using System;
using System.IO;
using RTS.AI;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace RTS.EditorTools
{
    /// <summary>
    /// Build bittikten sonra exe'nin yanına ai_root.txt yazar (içinde repo kökü, yani ai/.venv'in bulunduğu klasör).
    /// Build repo dışına (ör. Desktop\BuildFolder) alındığında AiServiceLauncher bu dosya sayesinde gateway'i bulur.
    /// Build başka bir makineye taşınırsa: ai/ klasörünü exe'nin yanına kopyalayın, ai_root.txt'yi düzenleyin
    /// veya RTS_AI_ROOT ortam değişkenini ayarlayın.
    /// </summary>
    public class RTSAiRootBuildStep : IPostprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows && report.summary.platform != BuildTarget.StandaloneWindows64)
                return;
            try
            {
                string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                if (!Directory.Exists(Path.Combine(repoRoot, "ai")))
                {
                    Debug.LogWarning($"[RTSAiRootBuildStep] '{repoRoot}\\ai' not found; {AiServiceLauncher.AiRootFileName} was not written.");
                    return;
                }
                string outputPath = report.summary.outputPath; // ...\Game.exe
                string exeDir = Path.GetDirectoryName(outputPath);
                if (string.IsNullOrEmpty(exeDir)) return;
                string file = Path.Combine(exeDir, AiServiceLauncher.AiRootFileName);
                File.WriteAllText(file,
                    "# AI services root (the folder that contains ai/.venv). Written by RTSAiRootBuildStep at build time." + Environment.NewLine +
                    repoRoot + Environment.NewLine);
                Debug.Log($"[RTSAiRootBuildStep] Wrote {file} -> {repoRoot}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RTSAiRootBuildStep] {AiServiceLauncher.AiRootFileName} could not be written: {e.Message}");
            }
        }
    }
}
#endif
