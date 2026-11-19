using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

/// <summary>
/// Backlog #4: ACM headers and decoded-signal statistics for speech, SFX and music, plus WAV dumps to listen to. Roughness is
/// the mean |s[n] - s[n-1]| over the mean |s[n]|: a decoder that skips subband synthesis leaves high-band energy, so it reads
/// far higher than natural speech (well under 1).
/// </summary>
internal static class AcmReport
{
    public static int Run(string dataDir, string? outDir)
    {
        var data = new GameData(dataDir);
        var mods = new TalkingHeadModSources(data);
        string[] picks = new[] { "sound/speech/cam/cam1.acm", "sound/speech/cam/cam2.acm", "sound/speech/cam/cam7.acm" }
            .Concat(new[] { "sound/sfx/icombat1.acm", "sound/sfx/wa81xxx1.acm", "sound/sfx/ammo.acm" })
            .Concat(data.FindPaths("music/").Where(p => p.EndsWith(".acm", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p).Take(1))
            .ToArray();
        Console.WriteLine("path | samples ch rate levels rows | seconds(mono) | roughness | peak");
        foreach (string path in picks)
        {
            byte[] bytes;
            if (!mods.TryReadMod(path, out byte[]? found) && !mods.TryReadBase(path, out found) || found == null) { Console.WriteLine($"{path} | missing"); continue; }
            bytes = found;
            int samples = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)), ch = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8)),
                rate = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10)), pack = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(12));
            DecodedAudio audio = AcmDecoder.Decode(bytes, forceMono: true);
            short[] s = new short[audio.TotalSamples];
            for (int i = 0; i < s.Length; i++) s[i] = BinaryPrimitives.ReadInt16LittleEndian(audio.Pcm16LittleEndian.AsSpan(i * 2));
            double level = s.Average(v => Math.Abs((double)v)), step = s.Skip(1).Select((v, i) => Math.Abs((double)v - s[i])).DefaultIfEmpty(0).Average();
            Console.WriteLine($"{path} | {samples} {ch} {rate} {pack & 15} {pack >> 4} | {samples / (double)rate:F2} | {(level > 0 ? step / level : 0):F3} | {s.Select(v => Math.Abs((int)v)).DefaultIfEmpty(0).Max()}");
            if (outDir != null)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllBytes(Path.Combine(outDir, path.Replace('/', '_').Replace(".acm", ".wav")), Wav(audio.Pcm16LittleEndian, audio.SampleRate, 1));
                File.WriteAllBytes(Path.Combine(outDir, path.Replace('/', '_')), bytes);
            }
        }
        return 0;
    }

    private static byte[] Wav(byte[] pcm, int rate, int channels)
    {
        var wav = new byte[44 + pcm.Length];
        void Text(int at, string t) { for (int i = 0; i < 4; i++) wav[at + i] = (byte)t[i]; }
        Text(0, "RIFF"); BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), 36 + pcm.Length); Text(8, "WAVE"); Text(12, "fmt ");
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16); BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), (short)channels); BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), rate * channels * 2); BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), (short)(channels * 2));
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16); Text(36, "data"); BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), pcm.Length);
        pcm.CopyTo(wav, 44);
        return wav;
    }
}
