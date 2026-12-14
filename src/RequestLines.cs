using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

// Limit memory *while* reading the line. A malformed line is drained through its
// terminator and reported once, so replies remain aligned with subsequent requests.
internal sealed class RequestLines
{
    public const int Limit = 65536;
    private readonly TextReader source;
    private readonly char[] buffer = new char[4096];
    private int offset, count;
    private bool afterCR;
    public bool TooLong { get; private set; }

    public RequestLines(TextReader source) { this.source = source; }

    public async Task<string> Next()
    {
        TooLong = false;
        var text = new StringBuilder();
        while (true)
        {
            if (offset == count)
            {
                count = await source.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                offset = 0;
                if (count == 0) return text.Length == 0 && !TooLong ? null : text.ToString();
            }
            if (afterCR)
            {
                afterCR = false;
                if (buffer[offset] == '\n') { offset++; continue; }
            }
            int start = offset;
            while (offset < count && buffer[offset] != '\r' && buffer[offset] != '\n') offset++;
            int length = offset - start;
            if (text.Length + length > Limit) TooLong = true;
            if (!TooLong) text.Append(buffer, start, length);
            if (offset == count) continue;
            afterCR = buffer[offset++] == '\r';
            return text.ToString();
        }
    }
}
