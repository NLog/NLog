//
// Copyright (c) 2004-2024 Jaroslaw Kowalski <jaak@jkowalski.net>, Kim Christensen, Julian Verdurmen
//
// All rights reserved.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions
// are met:
//
// * Redistributions of source code must retain the above copyright notice,
//   this list of conditions and the following disclaimer.
//
// * Redistributions in binary form must reproduce the above copyright notice,
//   this list of conditions and the following disclaimer in the documentation
//   and/or other materials provided with the distribution.
//
// * Neither the name of Jaroslaw Kowalski nor the names of its
//   contributors may be used to endorse or promote products derived from this
//   software without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
// AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
// IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
// ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
// LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
// CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
// SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
// INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
// CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
// ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF
// THE POSSIBILITY OF SUCH DAMAGE.
//

namespace NLog.Internal
{
    using System;
    using System.Text;
    using System.Threading;

    internal sealed class StringBuilderPool
    {
        private StringBuilder? _fastPool;
        private readonly SlowSlot[] _slowPool;

        private struct SlowSlot
        {
            public StringBuilder? Item;

            // Total 64-byte stride to reduce false sharing.
            // Struct with only object reference is not blittable, so [StructLayout(LayoutKind.Sequential, Size = 64)] alone will not affect managed layout.
#pragma warning disable CS0169 // The field is never used
            long _padding1; // NOSONAR
            long _padding2; // NOSONAR
            long _padding3; // NOSONAR
            long _padding4; // NOSONAR
            long _padding5; // NOSONAR
            long _padding6; // NOSONAR
            long _padding7; // NOSONAR
#pragma warning restore CS0169 // The field is never used
        }

        private readonly int _maxBuilderCapacity;

        public int MaxPoolCapacity => _slowPool.Length + 1;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="initialBuilderCapacity">Initial StringBuilder Size</param>
        /// <param name="maxBuilderCapacity">Max StringBuilder Size</param>
        public StringBuilderPool(
            int initialBuilderCapacity = 1024,
            int maxBuilderCapacity = 40 * 1024)
        {
            if (initialBuilderCapacity < 0)
                throw new ArgumentOutOfRangeException(nameof(initialBuilderCapacity));

            if (maxBuilderCapacity < initialBuilderCapacity)
                throw new ArgumentOutOfRangeException(nameof(maxBuilderCapacity));

            _maxBuilderCapacity = maxBuilderCapacity;

            // Pre-allocation of StringBuilders to ensure logging works in low-memory situations.
            _fastPool = new StringBuilder(10 * initialBuilderCapacity);

            var slowPoolCapacity = Environment.ProcessorCount > 4 ? 16 : 8;   // Must be power of two, since index is calculated with bitmask
            _slowPool = new SlowSlot[slowPoolCapacity];
            for (int i = 0; i < _slowPool.Length; ++i)
            {
                _slowPool[i].Item = new StringBuilder(initialBuilderCapacity);
            }
        }

        private static int GetCurrentManagedThreadId()
        {
#if !NET35
            return Environment.CurrentManagedThreadId;
#else
            return 0;
#endif
        }

        /// <summary>
        /// Takes StringBuilder from pool
        /// </summary>
        /// <returns>Allow return to pool</returns>
        public ItemHolder Acquire()
        {
            StringBuilder? item = _fastPool;

            // Benchmark shows CompareExchange gives better performance than Exchange when many threads
            if (item is null || item != Interlocked.CompareExchange(ref _fastPool, null, item))
            {
                int threadId = GetCurrentManagedThreadId();

                for (int i = 0; i < _slowPool.Length; i++)
                {
                    var index = (threadId + i) & (_slowPool.Length - 1);
                    item = _slowPool[index].Item;
                    if (item != null && ReferenceEquals(Interlocked.CompareExchange(ref _slowPool[index].Item, null, item), item))
                    {
                        return new ItemHolder(item, this, index);
                    }
                }

                // Pool exhausted.
                return new ItemHolder(new StringBuilder(), null, 0);
            }

            return new ItemHolder(item, this, -1);
        }

        /// <summary>
        /// Releases StringBuilder back to pool at its right place
        /// </summary>
        private void Release(StringBuilder stringBuilder, int poolIndex)
        {
            if (stringBuilder.Length > _maxBuilderCapacity)
            {
                // Avoid high memory usage by not keeping huge StringBuilders alive (Except one StringBuilder)
                int maxBuilderCapacity = poolIndex == -1 ? _maxBuilderCapacity * 10 : _maxBuilderCapacity;
                if (stringBuilder.Length > maxBuilderCapacity)
                {
                    // Clear() on a StringBuilder with chained char-buffers will allocate new single char-buffer with the total capacity.
                    // Removing all but one char makes the StringBuilder drop the chained char-buffers and avoids that allocation.
                    stringBuilder.Remove(0, stringBuilder.Length - 1);
                    if (stringBuilder.Capacity > maxBuilderCapacity)
                    {
                        stringBuilder.Capacity = _maxBuilderCapacity;   // Reset should stay below Large-Object-Heap (LOH) threshold
                    }
                }
            }

            stringBuilder.ClearBuilder();

            if (poolIndex == -1)
            {
                _fastPool = stringBuilder;
            }
            else
            {
                _slowPool[poolIndex].Item = stringBuilder;
            }
        }

        /// <summary>
        /// Keeps track of acquired pool item
        /// </summary>
        public
#if !NETFRAMEWORK
            readonly
#endif
            struct ItemHolder : IDisposable
        {
            public readonly StringBuilder Item;
            readonly StringBuilderPool? _owner;
            readonly int _poolIndex;

            public ItemHolder(StringBuilder stringBuilder, StringBuilderPool? owner, int poolIndex)
            {
                Item = stringBuilder;
                _owner = owner;
                _poolIndex = poolIndex;
            }

            /// <summary>
            /// Releases pool item back into pool
            /// </summary>
            public void Dispose()
            {
                _owner?.Release(Item, _poolIndex);
            }
        }
    }
}
