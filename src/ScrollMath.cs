using System;

namespace PatchVice
{
    // Where the thumb of a scroll bar is, and where the content goes when the thumb is moved. No Windows calls.
    public static class ScrollMath
    {
        // track: length of the bar. view: what is visible. content: everything. pos: how far the content is scrolled.
        // min: the shortest thumb. Returns false when there is nothing to scroll.
        public static bool Thumb(int track, int view, int content, int pos, int min, out int start, out int length)
        {
            start = 0;
            length = 0;
            if (track <= 0 || view <= 0 || content <= view) return false;
            length = (int)Math.Round((double)track * view / content);
            if (length < min) length = min;
            if (length > track) length = track;
            int range = content - view, room = track - length;
            if (pos < 0) pos = 0;
            if (pos > range) pos = range;
            start = room <= 0 ? 0 : (int)Math.Round((double)room * pos / range);
            return true;
        }

        // The scroll position for a thumb that starts at thumbStart.
        public static int Position(int track, int view, int content, int thumbStart, int thumbLength)
        {
            if (content <= view) return 0;
            int range = content - view, room = track - thumbLength;
            if (room <= 0) return 0;
            if (thumbStart < 0) thumbStart = 0;
            if (thumbStart > room) thumbStart = room;
            return (int)Math.Round((double)range * thumbStart / room);
        }

        // How far a turn of the wheel moves the content: step for each notch of 120. A touchpad or a fine wheel sends less
        // than a notch at a time, which still moves the content a little.
        public static int Wheel(int delta, int step)
        {
            return (int)((long)delta * step / 120);
        }
    }
}
