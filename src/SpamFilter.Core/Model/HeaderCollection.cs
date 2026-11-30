using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace SpamFilter.Core.Model
{
    public sealed class Header
    {
        public Header(string name, string value)
        {
            Name = (name ?? string.Empty).Trim();
            Value = value ?? string.Empty;
        }

        public string Name { get; }

        /// <summary>Unfolded raw value (encoded words are not decoded).</summary>
        public string Value { get; }

        public override string ToString() => Name + ": " + Value;
    }

    /// <summary>Ordered transport headers, topmost (most recently added) first.</summary>
    public sealed class HeaderCollection : IReadOnlyList<Header>
    {
        public static readonly HeaderCollection Empty = new HeaderCollection(Array.Empty<Header>());

        private readonly Header[] _headers;

        public HeaderCollection(IEnumerable<Header> headers)
        {
            _headers = (headers ?? Enumerable.Empty<Header>()).ToArray();
        }

        public int Count => _headers.Length;

        public Header this[int index] => _headers[index];

        public string GetFirst(string name)
        {
            foreach (var h in _headers)
            {
                if (string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)) return h.Value;
            }
            return null;
        }

        public IEnumerable<string> GetAll(string name) =>
            _headers.Where(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value);

        public bool Contains(string name) => GetFirst(name) != null;

        /// <summary>Indexes (positions in this collection) of headers with the given name.</summary>
        public IEnumerable<int> IndexesOf(string name)
        {
            for (var i = 0; i < _headers.Length; i++)
            {
                if (string.Equals(_headers[i].Name, name, StringComparison.OrdinalIgnoreCase)) yield return i;
            }
        }

        public IEnumerator<Header> GetEnumerator() => ((IEnumerable<Header>)_headers).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _headers.GetEnumerator();
    }
}
