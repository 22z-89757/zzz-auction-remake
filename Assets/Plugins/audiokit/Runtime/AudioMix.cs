using System;
using UnityEngine;

namespace audiokit
{
    /// <summary>保存单个通道的音量和静音开关。</summary>
    [Serializable]
    internal struct AudioLevel
    {
        [Range(0f, 1f)] public float volume;
        public bool muted;
        public static AudioLevel Full => new AudioLevel { volume = 1f };
    }

    /// <summary>管理各音频通道的默认值和本地偏好。</summary>
    [Serializable]
    internal sealed class AudioMix
    {
        [SerializeField] private AudioLevel master = AudioLevel.Full;
        [SerializeField] private AudioLevel music = AudioLevel.Full;
        [SerializeField] private AudioLevel voice = AudioLevel.Full;
        [SerializeField] private AudioLevel sound = AudioLevel.Full;
        [SerializeField] private bool rememberSettings = true;
        [SerializeField] private string preferencePrefix = "audiokit";
        [NonSerialized] private AudioLevel[] levels;
        [NonSerialized] private bool dirty;

        /// <summary>生成通道的本地存储键。</summary>
        private string Key(AudioBus bus) => preferencePrefix + "." + bus;

        /// <summary>首次访问时加载本地偏好，再返回对应通道设置。</summary>
        public AudioLevel Get(AudioBus bus)
        {
            if (levels == null)
            {
                levels = new[] { master, music, voice, sound };
                if (rememberSettings)
                {
                    for (int i = 0; i < levels.Length; i++)
                    {
                        string key = Key((AudioBus)i);
                        levels[i].volume = Mathf.Clamp01(PlayerPrefs.GetFloat(key + ".volume", levels[i].volume));
                        levels[i].muted = PlayerPrefs.GetInt(key + ".mute", levels[i].muted ? 1 : 0) != 0;
                    }
                }
            }
            return levels[(int)bus];
        }

        /// <summary>更新通道并按配置写入本地偏好。</summary>
        public void Set(AudioBus bus, AudioLevel level)
        {
            levels[(int)bus] = level;
            if (!rememberSettings) return;
            string key = Key(bus);
            PlayerPrefs.SetFloat(key + ".volume", level.volume);
            PlayerPrefs.SetInt(key + ".mute", level.muted ? 1 : 0);
            dirty = true;
        }

        /// <summary>仅在设置改变时写入磁盘。</summary>
        public void Flush()
        {
            if (!dirty) return;
            PlayerPrefs.Save();
            dirty = false;
        }
    }
}
