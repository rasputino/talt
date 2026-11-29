using Talt.Core.Rails;

namespace Talt.Client.Audio;

/// <summary>
/// Turns the train part poses into one audio source per train (feature 016 follow-up): the first
/// part in travel order whose rolling stock has an engine sound, so a train plays its leading
/// locomotive and wagons (<see cref="AudioDefinition.NoSound"/>) never take a voice.
/// </summary>
internal static class TrainAudioSources
{
    /// <summary>
    /// Fills <paramref name="into"/> and returns how many sources were written. Parts of one train must
    /// be contiguous and in travel order, as <see cref="TrainSystem.CopyPoses"/> writes them. Allocates nothing.
    /// </summary>
    public static int Build(ReadOnlySpan<TrainPartPose> poses, IReadOnlyList<RollingStockModel> models, Span<TrainAudioSource> into)
    {
        ArgumentNullException.ThrowIfNull(models);
        var count = 0;
        var currentTrain = -1;
        var emitted = false;
        foreach (var pose in poses)
        {
            if (pose.TrainId != currentTrain)
            {
                currentTrain = pose.TrainId;
                emitted = false;
            }

            if (emitted || (uint)pose.Model >= (uint)models.Count)
            {
                continue;
            }

            var soundId = models[pose.Model].SoundId;
            if (soundId == AudioDefinition.NoSound)
            {
                continue;
            }

            if (count >= into.Length)
            {
                break;
            }

            into[count++] = new TrainAudioSource(pose.TrainId, pose.Position, soundId);
            emitted = true;
        }

        return count;
    }
}
