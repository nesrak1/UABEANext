using System.Collections;
using System.Collections.Generic;

namespace UABEANext4.Logic.CabMap;

public class CabMapFileStringTable : IEnumerable<string>
{
    private readonly List<string> _stringTable = [];
    private readonly Dictionary<string, int> _stringTableLookup = [];

    public IReadOnlyList<string> StringTable { get; }
    public int Count => _stringTable.Count;

    public CabMapFileStringTable()
    {
        StringTable = _stringTable.AsReadOnly();
    }

    public void Clear()
    {
        _stringTable.Clear();
        _stringTableLookup.Clear();
    }

    public int GetOrAddString(string value)
    {
        if (!_stringTableLookup.TryGetValue(value, out var strIndex))
        {
            strIndex = StringTable.Count;
            _stringTable.Add(value);
            _stringTableLookup[value] = strIndex;
        }

        return strIndex;
    }

    public string this[int index] => StringTable[index];

    public IEnumerator<string> GetEnumerator() => _stringTable.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
