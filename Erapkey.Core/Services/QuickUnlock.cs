using System;

namespace Erapkey.Core.Services
{
    /// <summary>Rules shared by the unlock methods that skip the master password: Windows Hello and Face ID / Touch ID.</summary>
    public static class QuickUnlock
    {
        /// <summary>How long after the master password was last typed a quick unlock is still offered.</summary>
        public static readonly TimeSpan MasterPasswordInterval = TimeSpan.FromDays(14);
    }
}
