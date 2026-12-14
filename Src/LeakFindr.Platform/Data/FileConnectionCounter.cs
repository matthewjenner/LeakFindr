using System.Globalization;
using System.Text;
using LeakFindr.Core;
using LeakFindr.Core.Services;

namespace LeakFindr.Platform.Data;

/// <summary>The number of trial connections ever used, in a small file of its own so that it outlives the bank data.</summary>
public sealed class FileConnectionCounter(DataFolder folder) : IConnectionCounter
{
    internal const string FileName = "connections-used.txt";

    public int Read()
    {
        byte[]? file = folder.Read(FileName);
        if (file is null)
            return 0;
        // Never guessed: a count that is too low could waste a connection.
        return int.TryParse(Encoding.ASCII.GetString(file), NumberStyles.None, CultureInfo.InvariantCulture, out int used)
            ? used
            : throw new LeakFindrException("The count of used connections is unreadable. Set it to the number in Plaid's dashboard.");
    }

    public void Write(int used) => folder.Replace(FileName, Encoding.ASCII.GetBytes(used.ToString(CultureInfo.InvariantCulture)));
}
