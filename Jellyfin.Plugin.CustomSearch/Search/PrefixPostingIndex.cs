using System.Collections.Generic;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Trie-backed inverted index for word-prefix lookups. Shared prefixes use one trie node.
/// </summary>
internal sealed class PrefixPostingIndex
{
    private readonly Node _root = new();
    private int _prefixCount;
    private long _postingEntryCount;

    /// <summary>
    /// Gets the number of distinct indexed prefixes.
    /// </summary>
    public int PrefixCount => _prefixCount;

    /// <summary>
    /// Gets the total number of item identifiers stored across all prefix posting lists.
    /// </summary>
    public long PostingEntryCount => _postingEntryCount;

    /// <summary>
    /// Adds all prefixes of a word for an item.
    /// </summary>
    /// <param name="word">The normalized word.</param>
    /// <param name="internalId">The internal item identifier.</param>
    public void AddWord(string word, int internalId)
    {
        var node = _root;
        foreach (var character in word)
        {
            node = node.GetOrCreateChild(character);
            if (node.Posting is null)
            {
                node.Posting = [];
                _prefixCount++;
            }

            if (node.Posting.Add(internalId))
            {
                _postingEntryCount++;
            }
        }
    }

    /// <summary>
    /// Removes all prefixes of a word for an item.
    /// </summary>
    /// <param name="word">The normalized word.</param>
    /// <param name="internalId">The internal item identifier.</param>
    public void RemoveWord(string word, int internalId)
    {
        var path = new List<(Node Parent, char Character, Node Node)>(word.Length);
        var node = _root;
        foreach (var character in word)
        {
            if (!node.TryGetChild(character, out var child) || child is null)
            {
                return;
            }

            path.Add((node, character, child));
            node = child;
        }

        for (var index = path.Count - 1; index >= 0; index--)
        {
            var item = path[index];
            if (item.Node.Posting is not null && item.Node.Posting.Remove(internalId))
            {
                _postingEntryCount--;
                if (item.Node.Posting.Count == 0)
                {
                    item.Node.Posting = null;
                    _prefixCount--;
                }
            }

            if (item.Node.Posting is null && item.Node.ChildCount == 0)
            {
                item.Parent.RemoveChild(item.Character);
            }
            else
            {
                break;
            }
        }
    }

    /// <summary>
    /// Attempts to get the posting list for an exact prefix.
    /// </summary>
    /// <param name="prefix">The normalized prefix.</param>
    /// <param name="posting">The posting list when found.</param>
    /// <returns>True when the prefix exists.</returns>
    public bool TryGet(string prefix, out HashSet<int> posting)
    {
        var node = _root;
        foreach (var character in prefix)
        {
            if (!node.TryGetChild(character, out var child) || child is null)
            {
                posting = null!;
                return false;
            }

            node = child;
        }

        if (node.Posting is null)
        {
            posting = null!;
            return false;
        }

        posting = node.Posting;
        return true;
    }

    private sealed class Node
    {
        private Dictionary<char, Node>? _children;

        public HashSet<int>? Posting { get; set; }

        public int ChildCount => _children?.Count ?? 0;

        public Node GetOrCreateChild(char character)
        {
            _children ??= [];
            if (!_children.TryGetValue(character, out var child))
            {
                child = new Node();
                _children[character] = child;
            }

            return child;
        }

        public bool TryGetChild(char character, out Node? child)
        {
            if (_children is not null && _children.TryGetValue(character, out child))
            {
                return true;
            }

            child = null;
            return false;
        }

        public void RemoveChild(char character)
        {
            _children?.Remove(character);
        }
    }
}
