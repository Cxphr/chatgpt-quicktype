using System;

namespace QuickType
{
    internal enum InsertionOutcome
    {
        Inserted, InvalidTarget, SelectionNotEmpty, ReadOnly, UnsupportedText, Cancelled, Uncertain
    }

    internal sealed class TextInserter
    {
        readonly TargetTracker tracker;

        internal TextInserter(TargetTracker tracker)
        {
            this.tracker = tracker;
        }

        internal InsertionOutcome Insert(Target target, string answer)
        {
            return Insert(target, answer, null);
        }

        internal InsertionOutcome Insert(Target target, string answer, Func<bool> canWrite)
        {
            if (!IsValidText(answer)) return InsertionOutcome.UnsupportedText;
            if (!tracker.IsCurrent(target)) return InsertionOutcome.InvalidTarget;

            int style = Native.Style(target.Focus);
            if ((style & Native.EditMultiline) == 0 || (style & Native.EditPassword) != 0) return InsertionOutcome.InvalidTarget;
            if ((style & Native.EditReadOnly) != 0) return InsertionOutcome.ReadOnly;

            ulong options, limit, length;
            if (!Native.TryGetEditValue(target.Focus, Native.EmGetOptions, out options) ||
                !Native.TryGetEditValue(target.Focus, Native.EmGetLimit, out limit) ||
                !Native.TryGetEditValue(target.Focus, Native.WmGetTextLength, out length) ||
                limit == 0 || limit > int.MaxValue || length > int.MaxValue)
                return InsertionOutcome.InvalidTarget;
            if ((options & Native.EditReadOnly) != 0) return InsertionOutcome.ReadOnly;

            // This RichEdit uses one CR per paragraph in its selection coordinates.
            string text = answer.Replace("\r\n", "\r").Replace('\n', '\r');
            if (length + (uint)text.Length > limit) return InsertionOutcome.UnsupportedText;

            if (!tracker.IsCurrent(target)) return InsertionOutcome.InvalidTarget;
            uint start, end;
            if (!Native.TryGetSelection(target.Focus, out start, out end)) return InsertionOutcome.InvalidTarget;
            if (start != end) return InsertionOutcome.SelectionNotEmpty;
            if (!target.IsCurrent()) return InsertionOutcome.InvalidTarget;
            if ((Native.Style(target.Focus) & Native.EditReadOnly) != 0) return InsertionOutcome.ReadOnly;
            if (canWrite != null && !canWrite()) return InsertionOutcome.Cancelled;

            UIntPtr ignored;
            if (Native.ReplaceEditSelection(target.Focus, Native.EmReplaceSelection, new IntPtr(1), text,
                Native.EditMessageFlags, Native.EditTimeoutMs, out ignored) == IntPtr.Zero)
                return InsertionOutcome.Uncertain;

            // EM_REPLACESEL has no result. Confirm the caret advanced by the complete
            // insertion in the same editor, using offsets without retrieving text.
            uint afterStart, afterEnd;
            if (!tracker.IsCurrent(target) || !Native.TryGetSelection(target.Focus, out afterStart, out afterEnd) ||
                afterStart != afterEnd || afterEnd != (ulong)end + (uint)text.Length || !target.IsCurrent())
                return InsertionOutcome.Uncertain;

            return InsertionOutcome.Inserted;
        }

        static bool IsValidText(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsHighSurrogate(c))
                {
                    if (++i == value.Length || !char.IsLowSurrogate(value[i])) return false;
                }
                else if (char.IsLowSurrogate(c) || (char.IsControl(c) && c != '\r' && c != '\n' && c != '\t')) return false;
            }
            return true;
        }
    }
}
