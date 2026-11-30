/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CrimsonX.Services
{
    public static class ConnectProbeBatchRunner
    {
        public static async Task RunAsync(
            Queue<string> pending,
            int batchSize,
            Func<IReadOnlyList<string>, CancellationToken, Task> probeBatch,
            Func<bool> shouldKeepScheduling,
            CancellationToken ct)
        {
            if (pending == null) throw new ArgumentNullException(nameof(pending));
            if (probeBatch == null) throw new ArgumentNullException(nameof(probeBatch));

            int limit = Math.Max(1, batchSize);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (shouldKeepScheduling != null && !shouldKeepScheduling()) return;

                var batch = new List<string>(limit);
                while (batch.Count < limit && pending.Count > 0) batch.Add(pending.Dequeue());
                if (batch.Count == 0) return;

                await probeBatch(batch, ct).ConfigureAwait(false);
            }
        }
    }
}
