using NUnit.Framework;
using UnityEngine;
using System.IO;
using System;

public class AudioRecordingManager : MonoBehaviour
{
    public static AudioRecordingManager Instance { get; private set; }
    private bool isRecording = false;
    private AudioClip recordedClip;


    private void Awake()
    {
        // If an instance already exists, destroy duplicates
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }
    public void startRecording()
    {
        if (Microphone.devices.Length == 0)
        {
            Debug.LogWarning("No microphone detected!");
            return;
        }

        if (!isRecording)
        {
            recordedClip = Microphone.Start(null, false, 10, 44100); // record for 10s
            isRecording = true;
            Debug.Log("Recording started");
        }
    }

    // Stops recording and returns audio in .wav format
    public byte[] StopRecording()
    {
        if (!isRecording) return null;

        Microphone.End(null);
        isRecording = false;
        Debug.Log("Recording stopped");

        // Convert to WAV bytes in memory
        byte[] wavBytes = AudioClipToWav(recordedClip);

        return wavBytes;
    }

    // ================= WAV Export =================
    private byte[] AudioClipToWav(AudioClip clip)
    {
        float[] samples = new float[clip.samples * clip.channels];
        clip.GetData(samples, 0);

        using (var stream = new MemoryStream())
        {
            WriteWavHeader(stream, clip.channels, clip.frequency, clip.samples);

            foreach (float sample in samples)
            {
                short intSample = (short)(Mathf.Clamp(sample, -1f, 1f) * short.MaxValue);
                byte[] bytes = BitConverter.GetBytes(intSample);
                stream.Write(bytes, 0, bytes.Length);
            }

            return stream.ToArray();
        }
    }

    private void WriteWavHeader(Stream stream, int channels, int sampleRate, int samples)
    {
        int byteRate = sampleRate * channels * 2;

        byte[] header = new byte[44];
        System.Text.Encoding.UTF8.GetBytes("RIFF").CopyTo(header, 0);
        BitConverter.GetBytes(36 + samples * 2).CopyTo(header, 4);
        System.Text.Encoding.UTF8.GetBytes("WAVE").CopyTo(header, 8);
        System.Text.Encoding.UTF8.GetBytes("fmt ").CopyTo(header, 12);
        BitConverter.GetBytes(16).CopyTo(header, 16); // PCM chunk size
        BitConverter.GetBytes((short)1).CopyTo(header, 20); // Audio format (PCM)
        BitConverter.GetBytes((short)channels).CopyTo(header, 22);
        BitConverter.GetBytes(sampleRate).CopyTo(header, 24);
        BitConverter.GetBytes(byteRate).CopyTo(header, 28);
        BitConverter.GetBytes((short)(channels * 2)).CopyTo(header, 32); // block align
        BitConverter.GetBytes((short)16).CopyTo(header, 34); // bits per sample
        System.Text.Encoding.UTF8.GetBytes("data").CopyTo(header, 36);
        BitConverter.GetBytes(samples * channels * 2).CopyTo(header, 40);

        stream.Write(header, 0, header.Length);
    }

}
