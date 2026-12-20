using Elements.Core;
using FrooxEngine;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace ResoniteVarjoEye;

public class VarjoNativeInterface : VarjoInterface
{
    private IntPtr _session;
    private IntPtr _library;
    private long _lastGazeFrameNumber = -1;
    private long _lastEyeFrameNumber = -1;
    private bool _staleLogged;

    public override bool Initialize()
    {
        if (!LoadLibrary())
            return false;

        _session = varjo_SessionInit();
        if (_session == IntPtr.Zero)
        {
            UniLog.Error("Failed to initialize Varjo session");
            FreeLibraryHandle();
            return false;
        }

        if (!varjo_IsGazeAllowed(_session))
        {
            UniLog.Error("Gaze tracking is not allowed! Please enable it in the Varjo Base!");
            varjo_SessionShutDown(_session);
            _session = IntPtr.Zero;
            FreeLibraryHandle();
            return false;
        }

        varjo_GazeInit(_session);
        varjo_SyncProperties(_session);

        return true;
    }

    public override void Update()
    {
        if (_session == IntPtr.Zero)
        {
            // No session means no frames; consumers must not treat stale
            // data from a previous run as fresh.
            HasFreshData = false;
            return;
        }

        // Get's GazeData and EyeMeasurements from the Varjo SDK
        // Return value states whether or not the request was successful (true = has Data; false = Error occured)
        bool hasData = varjo_GetGazeData(_session, out gazeData, out eyeMeasurements);

        // When Varjo Base stalls, the SDK repeats the previous frame. A frame
        // only counts as fresh when both the gaze and the eye measurements
        // carry a newer frame number than last time.
        bool gazeFresh = hasData && gazeData.frameNumber != _lastGazeFrameNumber;
        bool eyeFresh = hasData && eyeMeasurements.frameNumber != _lastEyeFrameNumber;
        HasFreshData = gazeFresh && eyeFresh;

        if (hasData)
        {
            _lastGazeFrameNumber = gazeData.frameNumber;
            _lastEyeFrameNumber = eyeMeasurements.frameNumber;
        }

        if (!hasData)
        {
            // Log once per stall instead of every frame.
            if (!_staleLogged)
            {
                _staleLogged = true;
                UniLog.Error("Varjo stopped delivering gaze data");
            }
        }
        else
        {
            _staleLogged = false;
        }
    }

    public override void Teardown()
    {
        if (_session != IntPtr.Zero)
        {
            varjo_SessionShutDown(_session);
            _session = IntPtr.Zero;
        }
        FreeLibraryHandle();
        HasFreshData = false;
        // Without this, a re-initialized session could compare fresh frames
        // against stale counters and never count them as fresh.
        _lastGazeFrameNumber = -1;
        _lastEyeFrameNumber = -1;
    }

    public override string GetName() => "Varjo Native Interface";

    private bool LoadLibrary()
    {
        var path = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) + "\\..\\rml_libs\\VarjoLib.dll";

        _library = LoadLibrary(path);
        if (_library == IntPtr.Zero)
        {
            UniLog.Error(string.Concat("Unable to load library ", path));
            return false;
        }

        return true;
    }

    private void FreeLibraryHandle()
    {
        if (_library != IntPtr.Zero)
        {
            FreeLibrary(_library);
            _library = IntPtr.Zero;
        }
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = false, SetLastError = true)]
    private static extern IntPtr LoadLibrary(string lpFileName);

    [DllImport("kernel32", ExactSpelling = false, SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr hModule);

    [DllImport("VarjoLib", CharSet = CharSet.Auto)]
    private static extern IntPtr varjo_SessionInit();

    [DllImport("VarjoLib", CharSet = CharSet.Auto)]
    private static extern void varjo_SessionShutDown(IntPtr session);

    [DllImport("VarjoLib", CharSet = CharSet.Auto)]
    private static extern void varjo_GazeInit(IntPtr session);

    [DllImport("VarjoLib", CharSet = CharSet.Auto)]
    private static extern bool varjo_IsGazeAllowed(IntPtr session);

    [DllImport("VarjoLib", CharSet = CharSet.Auto)]
    private static extern bool varjo_GetGazeData(IntPtr session, out GazeData gaze, out EyeMeasurements eyeMeasurements);

    [DllImport("VarjoLib", CharSet = CharSet.Auto)]
    private static extern void varjo_SyncProperties(IntPtr session);
}