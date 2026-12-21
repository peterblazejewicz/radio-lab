// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Measures an episode file by decoding all of it through the system libsndfile and counting the decoded frames. The frame count that
/// the library reports at open comes from metadata, not from a decode, so it is only logged beside the count.
/// </summary>
/// <param name="logger">The logger.</param>
internal sealed partial class SndfileEpisodeMeter(ILogger<SndfileEpisodeMeter> logger) : IEpisodeMeter
{
    /// <summary>The file name of the system library, loaded at run time.</summary>
    private const string LibraryName = "libsndfile.so.1";

    /// <summary>The frames decoded by one read.</summary>
    private const int ChunkFrames = 8192;

    // The read-only mode of sf_open.
    private const int ReadMode = 0x10;

    /// <inheritdoc/>
    public bool IsAvailable { get; } = NativeLibrary.TryLoad(LibraryName, out _);

    /// <inheritdoc/>
    public Task<EpisodeMeasurement?> MeasureAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => this.Measure(path, cancellationToken), cancellationToken);

    [LibraryImport(LibraryName, EntryPoint = "sf_open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial SndfileHandle Open(string path, int mode, ref SfInfo info);

    [LibraryImport(LibraryName, EntryPoint = "sf_readf_short")]
    private static partial long ReadFrames(SndfileHandle file, [Out] short[] buffer, long frames);

    [LibraryImport(LibraryName, EntryPoint = "sf_close")]
    private static partial int CloseFile(IntPtr file);

    private EpisodeMeasurement? Measure(string path, CancellationToken cancellationToken)
    {
        string file = Path.GetFileName(path);
        try
        {
            // The format field must be zero when a file is opened for reading.
            SfInfo info = default;
            using SndfileHandle handle = Open(path, ReadMode, ref info);
            if (handle.IsInvalid || info.SampleRate <= 0 || info.Channels <= 0)
            {
                logger.LogWarning("Episode {File} cannot be opened for decoding.", file);
                return null;
            }

            short[] buffer = new short[ChunkFrames * info.Channels];
            long decoded = 0;
            long read;
            while ((read = ReadFrames(handle, buffer, ChunkFrames)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                decoded += read;
            }

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Episode {File}: {DecodedFrames} frames decoded at {SampleRate} Hz; the header states {HeaderFrames} frames.", file, decoded, info.SampleRate, info.Frames);
            }

            return decoded == 0 ? null : new EpisodeMeasurement(info.SampleRate, info.Channels, (double)decoded / info.SampleRate);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Episode {File} not decodable ({Failure}).", file, ex.GetType().Name);
            return null;
        }
    }

    // The SF_INFO struct of libsndfile: a 64-bit frame count, then five ints.
    [StructLayout(LayoutKind.Sequential)]
    private struct SfInfo
    {
        public long Frames;
        public int SampleRate;
        public int Channels;
        public int Format;
        public int Sections;
        public int Seekable;
    }

    /// <summary>An open libsndfile file, closed when the handle is released.</summary>
    private sealed class SndfileHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>Initializes a new instance of the <see cref="SndfileHandle"/> class; the interop code sets the pointer.</summary>
        public SndfileHandle()
            : base(ownsHandle: true)
        {
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle() => CloseFile(this.handle) == 0;
    }
}
