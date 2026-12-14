namespace audiokit
{
    /// <summary>区分总音量、音乐、语音和音效。</summary>
    public enum AudioBus { Master, Music, Voice, Sound }
    /// <summary>表示一次播放的结束原因。</summary>
    public enum PlaybackEnd { Completed, Stopped, Replaced, LoadFailed }

    /// <summary>通过槽位和代次标识一次播放，防止误操作已复用的音源。</summary>
    public readonly struct PlaybackHandle
    {
        private readonly AudioManager manager;
        private readonly int index;
        private readonly ulong generation;

        /// <summary>绑定管理器、音源下标和本次播放代次。</summary>
        internal PlaybackHandle(AudioManager manager, int index, ulong generation)
        {
            this.manager = manager;
            this.index = index;
            this.generation = generation;
        }

        public bool IsValid => manager && manager.IsCurrent(index, generation);
        /// <summary>暂停仍有效的播放。</summary>
        public bool Pause() => IsValid && manager.SetPaused(index, true);
        /// <summary>恢复仍有效的播放。</summary>
        public bool Resume() => IsValid && manager.SetPaused(index, false);
        /// <summary>停止仍有效的播放。</summary>
        public bool Stop() => IsValid && manager.Stop(index);
    }
}
