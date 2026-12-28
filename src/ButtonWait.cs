using System;

namespace TwoMice
{
    /// <summary>
    /// The main mouse's moves wait while we find out whose button was pressed. The hook and Raw Input both report
    /// each button, in either order, so we count them: just remembering "waiting" froze the mouse until the next
    /// click whenever Raw Input came first. A lost report can't freeze it either, thanks to the time limit.
    /// </summary>
    sealed class ButtonWait
    {
        const int LimitMs = 100;
        int ahead; // hook reports minus Raw Input reports
        long last;

        /// <summary>The hook saw a button or the wheel.</summary>
        public void Hooked(long now) { Expire(now); ahead++; last = now; }

        /// <summary>Raw Input told us whose it was. One message can hold several buttons.</summary>
        public void Identified(ushort flags, long now)
        {
            Expire(now);
            for (int f = flags; f != 0; f &= f - 1) ahead--;
            last = now;
        }

        public bool Waiting(long now) { Expire(now); return ahead > 0; }
        public void Reset() => ahead = 0;
        void Expire(long now) { if (now - last > LimitMs) ahead = 0; }
    }
}
