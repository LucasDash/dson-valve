using System;

namespace DsonValve;

internal static class TestProgram
{
    public static int Main()
    {
        // Tests construct their own small geometry and rig inputs; no DAZ assets are needed.
        try
        {
            ProbeChecks.Run();
            StaticMeshChecks.Run();
            SkinningChecks.Run();
            RigReaderChecks.Run();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
