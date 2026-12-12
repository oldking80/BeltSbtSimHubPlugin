using System;
using System.IO;
using System.Media;
using System.Text;

namespace BeltSbtSimHubPlugin
{
    internal enum EncoderTone { None, Minimum, Neutral, Maximum, Increase, Decrease }

    // Short PCM tones are generated in memory; no external sound files are needed.
    internal static class EncoderAudioFeedback
    {
        private const int SampleRate = 22050;
        private const int SegmentMilliseconds = 65;
        private static readonly SoundPlayer[] Players =
        {
            CreatePlayer(330, 0, 330),     // Nessuno: two low notes.
            CreatePlayer(392),             // Minimo: one low note.
            CreatePlayer(587),             // Neutro: one mid note.
            CreatePlayer(880, 0, 880),     // Massimo: two high notes.
            CreatePlayer(650, 880),        // Increase: rising notes.
            CreatePlayer(880, 650)         // Decrease: falling notes.
        };

        internal static void Play(EncoderTone tone) => Players[(int)tone].Play();

        private static SoundPlayer CreatePlayer(params int[] frequencies)
        {
            int samplesPerSegment = SampleRate * SegmentMilliseconds / 1000;
            int pcmBytes = frequencies.Length * samplesPerSegment * sizeof(short);
            var stream = new MemoryStream(44 + pcmBytes);
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, true))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + pcmBytes);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);                       // PCM format chunk length
                writer.Write((short)1);                 // PCM
                writer.Write((short)1);                 // Mono
                writer.Write(SampleRate);
                writer.Write(SampleRate * sizeof(short));
                writer.Write((short)sizeof(short));
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(pcmBytes);

                foreach (int frequency in frequencies)
                {
                    for (int i = 0; i < samplesPerSegment; i++)
                    {
                        double fadeIn = Math.Min(1.0, i / (SampleRate * 0.005));
                        double fadeOut = Math.Min(1.0, (samplesPerSegment - i) / (SampleRate * 0.008));
                        double envelope = Math.Min(fadeIn, fadeOut);
                        double phase = 2.0 * Math.PI * frequency * i / SampleRate;
                        writer.Write((short)(frequency == 0 ? 0 : Math.Sin(phase) * envelope * 6500));
                    }
                }
            }
            stream.Position = 0;
            var player = new SoundPlayer(stream);
            player.Load();
            return player;
        }
    }
}
