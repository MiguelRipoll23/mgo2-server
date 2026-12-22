using System.Collections;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Which ground of a stage can be reached from which, over its links and its hops.
/// </summary>
/// <remarks>
/// <para>
/// <b>A piece is ground a body can walk around in and come back to.</b> Two levels are in
/// one piece when each is reached from the other. A drop joins two pieces one way only, so
/// a home base on a tower reaches the street and the street does not reach it.
/// </para>
/// <para>
/// The pieces are numbered by Tarjan's algorithm, which closes a piece only after every
/// piece it leads to. What a piece reaches is therefore known in one pass over them.
/// </para>
/// </remarks>
public sealed class BotGroundReach
{
    private readonly int[] pieces;
    private readonly List<BitArray> reached = [];

    /// <summary>Works out the pieces of a grid.</summary>
    /// <param name="grid">The walk grid.</param>
    public BotGroundReach(BotWalkGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        pieces = new int[grid.NodeCount];
        var sizes = NumberPieces(grid);
        for (var piece = 0; piece < sizes.Count; piece++)
        {
            reached.Add(new BitArray(sizes.Count) { [piece] = true });
        }

        // A way out of a piece leads to a lower number, whose own row is complete by the
        // time a higher one reads it.
        foreach (var node in Enumerable.Range(0, grid.NodeCount).OrderBy(node => pieces[node]))
        {
            foreach (var next in Ways(grid, node))
            {
                if (pieces[next] != pieces[node])
                {
                    reached[pieces[node]].Or(reached[pieces[next]]);
                }
            }
        }

        MainPiece = sizes.Count == 0 ? -1 : sizes.IndexOf(sizes.Max());
    }

    /// <summary>The largest piece, which is the stage's own ground.</summary>
    public int MainPiece { get; }

    /// <summary>The piece a node belongs to.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The piece's number.</returns>
    public int PieceOf(int node) => pieces[node];

    /// <summary>Whether a route leads from one node to another.</summary>
    /// <param name="from">The node it would leave.</param>
    /// <param name="to">The node it would arrive at.</param>
    /// <returns><c>true</c> when one does.</returns>
    public bool Reaches(int from, int to) => reached[pieces[from]][pieces[to]];

    /// <summary>Numbers every node's piece, and answers how many nodes each holds.</summary>
    private List<int> NumberPieces(BotWalkGrid grid)
    {
        var sizes = new List<int>();
        var order = new int[grid.NodeCount];
        var low = new int[grid.NodeCount];
        var isOpen = new bool[grid.NodeCount];
        var open = new Stack<int>();
        var walk = new Stack<(int Node, IEnumerator<int> Ways)>();
        var visited = 0;

        void Enter(int node)
        {
            order[node] = low[node] = ++visited;
            isOpen[node] = true;
            open.Push(node);
            walk.Push((node, Ways(grid, node).GetEnumerator()));
        }

        for (var seed = 0; seed < grid.NodeCount; seed++)
        {
            if (order[seed] != 0)
            {
                continue;
            }

            Enter(seed);
            while (walk.TryPeek(out var current))
            {
                if (current.Ways.MoveNext())
                {
                    var next = current.Ways.Current;
                    if (order[next] == 0)
                    {
                        Enter(next);
                    }
                    else if (isOpen[next])
                    {
                        low[current.Node] = Math.Min(low[current.Node], order[next]);
                    }

                    continue;
                }

                walk.Pop();
                if (walk.TryPeek(out var parent))
                {
                    low[parent.Node] = Math.Min(low[parent.Node], low[current.Node]);
                }

                if (low[current.Node] == order[current.Node])
                {
                    sizes.Add(Close(current.Node, sizes.Count));
                }
            }
        }

        return sizes;

        int Close(int root, int piece)
        {
            var size = 0;
            int node;
            do
            {
                node = open.Pop();
                isOpen[node] = false;
                pieces[node] = piece;
                size++;
            }
            while (node != root);

            return size;
        }
    }

    /// <summary>Every node a body can go to next from a node.</summary>
    private static IEnumerable<int> Ways(BotWalkGrid grid, int node)
    {
        var column = grid.ColumnOf(node);
        for (var direction = 0; direction < BotWalkGrid.Directions.Length; direction++)
        {
            var neighbour = grid.Neighbour(node, column, direction);
            if (neighbour >= 0)
            {
                yield return neighbour;
            }
        }

        for (var hop = grid.FirstHop(node); hop < grid.Hops.Count && grid.Hops[hop].From == node; hop++)
        {
            yield return grid.Hops[hop].To;
        }
    }
}
