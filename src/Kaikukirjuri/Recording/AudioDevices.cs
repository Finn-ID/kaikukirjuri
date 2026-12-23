using NAudio.CoreAudioApi;

namespace Kaikukirjuri.Recording;

/// <summary>
/// The computer's active microphones and audio outputs, and the default devices of the communications role, which Teams uses.
/// </summary>
public static class AudioDevices
{
    public static List<MMDevice> Microphones() => Active(DataFlow.Capture);
    public static List<MMDevice> Outputs() => Active(DataFlow.Render);

    public static MMDevice? DefaultMicrophone() => Default(DataFlow.Capture);
    public static MMDevice? DefaultOutput() => Default(DataFlow.Render);

    public static MMDevice? ById(string id)
    {
        try { return new MMDeviceEnumerator().GetDevice(id); }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    private static List<MMDevice> Active(DataFlow flow) =>
        [.. new MMDeviceEnumerator().EnumerateAudioEndPoints(flow, DeviceState.Active)];

    private static MMDevice? Default(DataFlow flow)
    {
        var enumerator = new MMDeviceEnumerator();
        return enumerator.HasDefaultAudioEndpoint(flow, Role.Communications)
            ? enumerator.GetDefaultAudioEndpoint(flow, Role.Communications)
            : null;
    }
}
