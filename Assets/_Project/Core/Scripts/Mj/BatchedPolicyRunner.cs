using System;
using Unity.Collections;
using Unity.Jobs;

namespace PoBox.Mj
{
    /// <summary>
    /// Parallel worker-thread batch runner for up to 16 shipped <see cref="MlpPolicy"/> instances
    /// (accelerating 8-boxer Melee frames on multi-core phones without altering any single policy's
    /// 64-byte-aligned Burst arithmetic or requiring retraining).
    /// </summary>
    public sealed class BatchedPolicyRunner : IDisposable
    {
        public struct Entry
        {
            public MlpPolicy policy;
            public float[] observation;
            public float[] actions;
            public float value;
        }

        NativeArray<JobHandle> _handles;
        int _capacity;

        public BatchedPolicyRunner(int capacity = 16)
        {
            _capacity = Math.Max(1, capacity);
            _handles = new NativeArray<JobHandle>(_capacity, Allocator.Persistent);
        }

        /// <summary>
        /// Schedules every valid policy in <paramref name="entries"/> across Unity's Job Worker threads,
        /// flushes the queue, waits for completion, and writes bit-exact actions + critic values back.
        /// </summary>
        public int EvaluateAll(Entry[] entries, int count)
        {
            if (entries == null || count <= 0) return 0;
            int n = Math.Min(count, Math.Min(entries.Length, _capacity));
            int scheduled = 0;

            for (int i = 0; i < n; i++)
            {
                MlpPolicy p = entries[i].policy;
                if (p == null || entries[i].observation == null || entries[i].actions == null) continue;
                _handles[scheduled++] = p.Schedule(entries[i].observation);
            }

            if (scheduled == 0) return 0;
            JobHandle.ScheduleBatchedJobs();
            JobHandle.CompleteAll(_handles.GetSubArray(0, scheduled));

            for (int i = 0; i < n; i++)
            {
                MlpPolicy p = entries[i].policy;
                if (p == null || entries[i].observation == null || entries[i].actions == null) continue;
                entries[i].value = p.ReadOutput(entries[i].actions);
            }

            return scheduled;
        }

        public void Dispose()
        {
            if (_handles.IsCreated) _handles.Dispose();
        }
    }
}
