using System;
using System.Collections.Generic;
using FLTCOM.Core.Protocol;

namespace FLTCOM.Core.Surface
{
    /// <summary>
    /// Samples relief tiles a little at a time, so the game never stalls a frame for the map. The display's latest
    /// request replaces the queue; a tile already half sampled is finished first. Finished tiles are kept, up to
    /// <see cref="CacheLimit"/>, and answered at once when asked for again.
    /// </summary>
    public sealed class ReliefQueue
    {
        public const int CacheLimit = 512;
        public const int RequestLimit = 96;

        private readonly Dictionary<(string Body, uint Level, uint X, uint Y), LinkedListNode<ReliefTile>> _cache =
            new Dictionary<(string, uint, uint, uint), LinkedListNode<ReliefTile>>();
        private readonly LinkedList<ReliefTile> _recent = new LinkedList<ReliefTile>();
        private readonly Queue<(string Body, uint Level, uint X, uint Y)> _waiting = new Queue<(string, uint, uint, uint)>();
        private Partial? _partial;

        public int Waiting => _waiting.Count + (_partial != null ? 1 : 0);

        /// <summary>Replaces the queue with what the request asks for, and returns the tiles already sampled.</summary>
        public IReadOnlyList<ReliefTile> Request(SurfaceRequest request)
        {
            _waiting.Clear();
            var ready = new List<ReliefTile>();
            var seen = new HashSet<(string, uint, uint, uint)>();
            foreach (ReliefTileKey key in request.Tiles)
            {
                var id = (request.Body, key.Level, key.X, key.Y);
                if (seen.Count >= RequestLimit || !ReliefGrid.IsValid(key.Level, key.X, key.Y) || !seen.Add(id))
                {
                    continue;
                }
                if (_cache.TryGetValue(id, out var node))
                {
                    Touch(node);
                    ready.Add(node.Value);
                }
                else if (_partial == null || _partial.Id != id)
                {
                    _waiting.Enqueue(id);
                }
            }
            return ready;
        }

        /// <summary>
        /// Samples while <paramref name="moreTime"/> says so, and returns a tile when one is finished. terrainOf gives a
        /// body's altitude at (latitude, longitude) in degrees, or null for a body the game does not know; its tiles are
        /// dropped.
        /// </summary>
        public ReliefTile? Step(Func<string, Func<double, double, double>?> terrainOf, Func<bool> moreTime)
        {
            while (true)
            {
                if (_partial == null)
                {
                    if (_waiting.Count == 0)
                    {
                        return null;
                    }
                    var id = _waiting.Dequeue();
                    if (_cache.ContainsKey(id))
                    {
                        continue;
                    }
                    var terrain = terrainOf(id.Body);
                    if (terrain == null)
                    {
                        continue;
                    }
                    _partial = new Partial(id, terrain);
                }

                Partial work = _partial;
                const int total = ReliefGrid.TileSize * ReliefGrid.TileSize;
                while (work.Next < total)
                {
                    int column = work.Next % ReliefGrid.TileSize;
                    int row = work.Next / ReliefGrid.TileSize;
                    var (lat, lon) = ReliefGrid.Sample(work.Id.Level, work.Id.X, work.Id.Y, column, row);
                    work.Heights[work.Next++] = work.Terrain(lat, lon);
                    if (work.Next % ReliefGrid.TileSize == 0 && !moreTime())
                    {
                        return null;
                    }
                }

                _partial = null;
                string heights = ReliefGrid.Encode(work.Heights, out double min, out double max);
                var tile = new ReliefTile(work.Id.Body, work.Id.Level, work.Id.X, work.Id.Y, ReliefGrid.TileSize, ReliefGrid.TileSize, min, max, heights);
                Remember(work.Id, tile);
                return tile;
            }
        }

        private void Remember((string, uint, uint, uint) id, ReliefTile tile)
        {
            _cache[id] = _recent.AddFirst(tile);
            while (_recent.Count > CacheLimit)
            {
                ReliefTile oldest = _recent.Last!.Value;
                _recent.RemoveLast();
                _cache.Remove((oldest.Body, oldest.Level, oldest.X, oldest.Y));
            }
        }

        private void Touch(LinkedListNode<ReliefTile> node)
        {
            _recent.Remove(node);
            _recent.AddFirst(node);
        }

        private sealed class Partial
        {
            public Partial((string, uint, uint, uint) id, Func<double, double, double> terrain)
            {
                Id = id;
                Terrain = terrain;
            }

            public (string Body, uint Level, uint X, uint Y) Id { get; }

            public Func<double, double, double> Terrain { get; }

            public double[] Heights { get; } = new double[ReliefGrid.TileSize * ReliefGrid.TileSize];

            public int Next { get; set; }
        }
    }
}
