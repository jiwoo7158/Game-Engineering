using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace GameEngineering.DemoEval
{
    /// <summary>UTF-8(BOM) CSV 파일 하나. 엑셀에서 한글이 깨지지 않는다.</summary>
    internal sealed class DemoCsvWriter : IDisposable
    {
        private StreamWriter _writer;

        public string Path { get; }

        public DemoCsvWriter(string path, params string[] header)
        {
            Path = path;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? ".");
            _writer = new StreamWriter(path, false, new UTF8Encoding(true)) { AutoFlush = true };
            WriteRow(header);
        }

        public void WriteRow(params object[] values)
        {
            if (_writer == null)
                return;
            var line = new StringBuilder();
            for (int index = 0; index < values.Length; index++)
            {
                if (index > 0)
                    line.Append(',');
                line.Append(Escape(Format(values[index])));
            }
            _writer.WriteLine(line.ToString());
        }

        public void Dispose()
        {
            _writer?.Dispose();
            _writer = null;
        }

        private static string Format(object value) => value switch
        {
            null => string.Empty,
            float number => number.ToString("0.###", CultureInfo.InvariantCulture),
            double number => number.ToString("0.###", CultureInfo.InvariantCulture),
            bool flag => flag ? "1" : "0",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()
        };

        private static string Escape(string value)
        {
            value ??= string.Empty;
            value = value.Replace("\r", " ").Replace("\n", " ");
            return value.IndexOfAny(new[] { ',', '"' }) >= 0
                ? "\"" + value.Replace("\"", "\"\"") + "\""
                : value;
        }
    }
}
