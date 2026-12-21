// "ALVR Dashboard.exe": ALVR's driver looks for a program of this name in its own folder and only then
// restarts SteamVR after adapting to the phone. This one shows nothing and ends with OrbitBoxVR.exe.
// Opened by hand or by SteamVR's menu, it opens OrbitBox VR.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

[assembly: AssemblyTitle("OrbitBox VR (ALVR)")]
[assembly: AssemblyProduct("OrbitBox VR")]

static class Companion
{
    static void Main(string[] args)
    {
        if (args.Length == 0)
        {
            Process.Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "OrbitBoxVR.exe"));
            return;
        }
        try { Process.GetProcessById(int.Parse(args[0])).WaitForExit(); }
        catch (ArgumentException) { } // already closed
    }
}
