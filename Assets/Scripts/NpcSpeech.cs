using System;
using System.Text;
using Process = System.Diagnostics.Process;
using UnityEngine;

public class NpcSpeech : IDisposable
{
    Process activeProcess;

    public bool Enabled { get; set; } = true;
    public int Rate { get; set; }

    public static bool IsSupported =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        true;
#else
        false;
#endif

    public void Initialize()
    {
        // PowerShell TTS does not need upfront initialization.
    }

    public void Speak(string text)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text))
            return;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Stop();

        int rate = Mathf.Clamp(Rate, -10, 10);
        string encodedText = Convert.ToBase64String(Encoding.UTF8.GetBytes(text.Trim()));

        string script =
            "Add-Type -AssemblyName System.Speech; " +
            "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
            $"$s.Rate = {rate}; " +
            $"$t = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{encodedText}')); " +
            "$s.Speak($t)";

        try
        {
            activeProcess = Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + script + "\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch (Exception e)
        {
            Debug.LogWarning("NpcSpeech: speak failed — " + e.Message);
        }
#else
        Debug.Log("NpcSpeech: text-to-speech is only supported on Windows.");
#endif
    }

    public void Stop()
    {
        if (activeProcess == null)
            return;

        try
        {
            if (!activeProcess.HasExited)
                activeProcess.Kill();
        }
        catch
        {
            // Ignore process cleanup errors.
        }
        finally
        {
            activeProcess.Dispose();
            activeProcess = null;
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
