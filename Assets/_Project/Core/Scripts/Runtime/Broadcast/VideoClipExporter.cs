using UnityEngine;

namespace PoBox.Broadcast
{
    /// <summary>
    /// Removed: the KO clip exporter wrote JPEG frames to persistentDataPath/clips that nothing ever read.
    /// This empty component only keeps Arena.unity and Melee.unity free of a missing script; delete the
    /// component from those two scenes (with the editor closed or through it), then delete this file.
    /// </summary>
    [AddComponentMenu("")]
    public class VideoClipExporter : MonoBehaviour
    {
    }
}
