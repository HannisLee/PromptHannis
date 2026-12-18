using System;

namespace PromptHannis;

public sealed partial class MainWindow
{
    // Keep surrounding notes out of the prompt, even when the draft is edited.
    private sealed record Link(string Id, string Prefix, string Suffix, string Original);
    private Link? _linked;

    private void TrackTranscript()
    {
        _linked = null;
        string doc = Editor.Text;
        if (_entry == null || !_entry.Matches(doc) || _clips.Count == 0) return;
        int end = _entry.Start + _entry.Length;
        foreach (string kind in new[] { "去语气词", "完整转写", "实时转写", "上次转写" })
        {
            var item = _cloud.Find(CloudPrompt.LocalId(_clips[^1], kind));
            if (item == null) continue;
            string value = item.Content.ReplaceLineEndings("\r");
            int start = end - value.Length;
            if (start >= _entry.Start && doc.AsSpan(start, value.Length).SequenceEqual(value))
            {
                _linked = new(item.Id, doc[..start], doc[end..], value);
                return;
            }
        }
    }

    private void SavePromptEdit()
    {
        if (_linked is not { } link) return;
        string doc = Editor.Text;
        if (doc.Length < link.Prefix.Length + link.Suffix.Length ||
            !doc.StartsWith(link.Prefix, StringComparison.Ordinal) ||
            !doc.EndsWith(link.Suffix, StringComparison.Ordinal)) return;
        string text = doc[link.Prefix.Length..(doc.Length - link.Suffix.Length)];
        if (string.IsNullOrWhiteSpace(text)) { _linked = null; return; }
        if (text == link.Original) return;
        var item = _cloud.Find(link.Id);
        if (item == null || item.Content.ReplaceLineEndings("\r") != link.Original)
        {
            _linked = null;
            Status("云端记录已变更，当前编辑仅保留在本地正文。");
            return;
        }
        _cloud.Edit(item, text);
        _linked = link with { Original = text };
    }
}
