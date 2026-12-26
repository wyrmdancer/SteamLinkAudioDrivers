using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

public static class SteamAudioCheck
{
    const string Mic = "Steam Streaming Microphone";
    const string Speakers = "Steam Streaming Speakers";

    static MMDevice Find(IEnumerable<MMDevice> devices, string name, DataFlow flow)
    {
        var matches = devices.Where(d => d.State == DeviceState.Active &&
            d.DataFlow == flow && d.DeviceFriendlyName == name).ToArray();
        if (matches.Length != 1)
            throw new Exception(String.Format("Expected one active {0} on {1}, found {2}",
                flow, name, matches.Length));
        return matches[0];
    }

    // Magnitude of one Fourier component on the first channel.
    static double Amplitude(List<float> samples, int rate, int hz)
    {
        double real = 0, imaginary = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            double angle = 2 * Math.PI * i * hz / rate;
            real += samples[i] * Math.Cos(angle);
            imaginary += samples[i] * Math.Sin(angle);
        }
        return 2 * Math.Sqrt(real * real + imaginary * imaginary) / samples.Count;
    }

    static bool Tone(MMDevice output, MMDevice input, int hz, int other, bool expectSilence = false, double gain = 0.01)
    {
        using (var player = new WasapiOut(output, AudioClientShareMode.Shared, false, 50))
        using (var recorder = input == null ? new WasapiLoopbackCapture(output) : new WasapiCapture(input))
        {
            var format = recorder.WaveFormat;
            if (format.Encoding != WaveFormatEncoding.IeeeFloat || format.BitsPerSample != 32)
                throw new Exception("Expected float32 WASAPI capture");
            var samples = new List<float>();
            recorder.DataAvailable += (sender, e) => {
                lock (samples)
                {
                    for (int i = 0; i < e.BytesRecorded; i += format.BlockAlign)
                        samples.Add(BitConverter.ToSingle(e.Buffer, i));
                }
            };
            var tone = new SignalGenerator(48000, 2) {
                Frequency = hz, Gain = gain, Type = SignalGeneratorType.Sin
            };
            player.Init(tone.ToWaveProvider());
            recorder.StartRecording();
            player.Play();
            Thread.Sleep(500);
            lock (samples) samples.Clear();
            Thread.Sleep(1000);
            player.Stop();
            recorder.StopRecording();
            lock (samples)
            {
                if (samples.Count < format.SampleRate / 2)
                {
                    Console.WriteLine("FAIL insufficient frames: {0}", samples.Count);
                    return false;
                }
                double signal = Amplitude(samples, format.SampleRate, hz);
                double noise = Amplitude(samples, format.SampleRate, other);
                // Allow one 16-bit quantization step for dither, but reject a residual tone.
                double peak = samples.Max(x => Math.Abs(x));
                bool pass = expectSilence
                    ? peak <= 1.0 / 32768 && signal < 0.000001
                    : signal > 0.00001 && signal > noise * 10;
                Console.WriteLine("{0} {1} Hz amplitude={2:G4} reference={3:G4} peak={4:G4}",
                    pass ? "PASS" : "FAIL", hz, signal, noise, peak);
                return pass;
            }
        }
    }

    static bool Route(string label, MMDevice output, MMDevice input)
    {
        Console.WriteLine(label);
        try
        {
            if (input != null)
            {
                using (var render = output.AudioClient)
                using (var capture = input.AudioClient)
                {
                    var a = render.MixFormat;
                    var b = capture.MixFormat;
                    Console.WriteLine("Render {0} Hz/{1} ch, capture {2} Hz/{3} ch",
                        a.SampleRate, a.Channels, b.SampleRate, b.Channels);
                    if (a.SampleRate != b.SampleRate || a.Channels != b.Channels)
                        Console.WriteLine("WARN Match formats in mmsys.cpl to avoid pitch changes.");
                }
            }
            bool first = Tone(output, input, 997, 1531);
            return Tone(output, input, 1531, 997) && first;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL {0} 0x{1:X8} {2}", label, ex.HResult, ex.Message);
            if (ex is UnauthorizedAccessException)
                Console.WriteLine("Check Windows microphone access for desktop apps.");
            return false;
        }
    }

    static bool CheckMute(MMDevice speakers, MMDevice aux)
    {
        var volume = speakers.AudioEndpointVolume;
        float initial = volume.MasterVolumeLevelScalar;
        bool muted = volume.Mute;
        if (muted) throw new Exception("Mute test requires initially unmuted speakers");
        try
        {
            volume.MasterVolumeLevelScalar = 0.1f;
            float before = volume.MasterVolumeLevelScalar;
            Console.WriteLine("AUX before mute");
            if (!Tone(speakers, aux, 997, 1531)) return false;
            volume.Mute = true;
            Thread.Sleep(400);
            float after = volume.MasterVolumeLevelScalar;
            Console.WriteLine("Mute={0}, level {1} -> {2}", volume.Mute, before, after);
            bool stable = volume.Mute && before < 0.15f && Math.Abs(after - before) < 0.01f;
            Console.WriteLine("AUX during endpoint mute (expect silence)");
            bool silent = Tone(speakers, aux, 997, 1531, true);
            stable &= volume.Mute && Math.Abs(volume.MasterVolumeLevelScalar - before) < 0.01f;
            volume.Mute = false;
            stable &= !volume.Mute && Math.Abs(volume.MasterVolumeLevelScalar - before) < 0.01f;
            Console.WriteLine("{0} mute and volume controls", stable ? "PASS" : "FAIL");
            Console.WriteLine("AUX during source mute (expect silence)");
            bool sourceSilent = Tone(speakers, aux, 997, 1531, true, 0);
            Console.WriteLine("AUX after unmute");
            bool resumed = Tone(speakers, aux, 997, 1531);
            return stable && silent && sourceSilent && resumed;
        }
        finally
        {
            volume.MasterVolumeLevelScalar = 0;
            volume.Mute = muted;
            volume.MasterVolumeLevelScalar = initial;
        }
    }

    public static void Run(bool signal, bool mute, bool aux)
    {
        using (var enumerator = new MMDeviceEnumerator())
        {
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.All, DeviceState.All)
                .Where(d => d.DeviceFriendlyName == Mic || d.DeviceFriendlyName == Speakers).ToArray();
            try
            {
                foreach (var d in devices)
                    Console.WriteLine("{0} {1} {2}", d.State, d.DataFlow, d.FriendlyName);
                var speakers = Find(devices, Speakers, DataFlow.Render);
                var source = Find(devices, Mic, DataFlow.Render);
                var mic = Find(devices, Mic, DataFlow.Capture);
                Console.WriteLine("PASS required endpoints");
                bool ok = true;
                if (signal)
                {
                    ok &= Route("Microphone cable", source, mic);
                    ok &= Route("Speakers WASAPI loopback", speakers, null);
                }
                if (aux)
                    ok &= Route("Speakers cable", speakers, Find(devices, Speakers, DataFlow.Capture));
                if (mute) ok &= CheckMute(speakers, Find(devices, Speakers, DataFlow.Capture));
                if (!signal && !aux) Console.WriteLine("SKIP two-tone signal tests");
                if (!mute) Console.WriteLine("SKIP mute test");
                if (!ok) throw new Exception("Audio check failed");
            }
            finally
            {
                foreach (var d in devices) d.Dispose();
            }
        }
    }
}
