namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>
/// Optimal one-to-one matching of rows to columns (the Hungarian algorithm), used to map hypothesis speakers
/// to reference speakers before scoring.
/// </summary>
/// <example>
/// <code>
/// OptimalAssignment.Maximize(new double[,] { { 9, 1 }, { 2, 8 } }); // [0, 1]
/// </code>
/// </example>
internal static class OptimalAssignment
{
    /// <summary>
    /// For every row, returns the column it is matched to so that the total gain is maximal, or -1 when the row
    /// stays unmatched (more rows than columns). The matrix may be rectangular.
    /// </summary>
    public static int[] Maximize(double[,] gain)
    {
        var rows = gain.GetLength(0);
        var columns = gain.GetLength(1);
        var size = Math.Max(rows, columns);
        var rowOfColumn = Solve(PaddedCosts(gain, size), size);

        var columnOfRow = Enumerable.Repeat(-1, rows).ToArray();
        for (var column = 1; column <= size; column++)
            if (rowOfColumn[column] - 1 < rows && column - 1 < columns)
                columnOfRow[rowOfColumn[column] - 1] = column - 1;
        return columnOfRow;
    }

    /// <summary>One-based square cost matrix (negated gains, zero padding) for <see cref="Solve"/>.</summary>
    private static double[,] PaddedCosts(double[,] gain, int size)
    {
        var cost = new double[size + 1, size + 1];
        for (var row = 0; row < gain.GetLength(0); row++)
            for (var column = 0; column < gain.GetLength(1); column++)
                cost[row + 1, column + 1] = -gain[row, column];
        return cost;
    }

    /// <summary>Minimum-cost assignment on a one-based square matrix; returns the row (one-based) of every column.</summary>
    private static int[] Solve(double[,] cost, int size)
    {
        var rowPotential = new double[size + 1];
        var columnPotential = new double[size + 1];
        var rowOfColumn = new int[size + 1];
        var previousColumn = new int[size + 1];
        for (var row = 1; row <= size; row++)
        {
            rowOfColumn[0] = row;
            var column0 = 0;
            var minimum = Enumerable.Repeat(double.PositiveInfinity, size + 1).ToArray();
            var used = new bool[size + 1];
            do
            {
                used[column0] = true;
                var row0 = rowOfColumn[column0];
                var delta = double.PositiveInfinity;
                var column1 = 0;
                for (var column = 1; column <= size; column++)
                {
                    if (used[column]) continue;
                    var current = cost[row0, column] - rowPotential[row0] - columnPotential[column];
                    if (current < minimum[column])
                    {
                        minimum[column] = current;
                        previousColumn[column] = column0;
                    }
                    if (minimum[column] < delta)
                    {
                        delta = minimum[column];
                        column1 = column;
                    }
                }
                for (var column = 0; column <= size; column++)
                {
                    if (used[column])
                    {
                        rowPotential[rowOfColumn[column]] += delta;
                        columnPotential[column] -= delta;
                    }
                    else
                        minimum[column] -= delta;
                }
                column0 = column1;
            } while (rowOfColumn[column0] != 0);
            do
            {
                var column1 = previousColumn[column0];
                rowOfColumn[column0] = rowOfColumn[column1];
                column0 = column1;
            } while (column0 != 0);
        }
        return rowOfColumn;
    }
}
