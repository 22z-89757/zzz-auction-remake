using System;
using System.Collections.Generic;
using UnityEngine;

namespace audiokit
{
    /// <summary>统一管理音乐、语音和音效通道，按需复用音源。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Audio/audiokit")]
    public sealed class AudioManager : MonoBehaviour
    {
        [SerializeField] private bool persistAcrossScenes = false;
        [SerializeField, Min(1)] private int maxSoundSources = 16;
        [SerializeField, Min(0.01f)] private float minDistance = 1f;
        [SerializeField, Min(0.01f)] private float maxDistance = 40f;
        [SerializeField] private AudioRolloffMode rolloff = AudioRolloffMode.Logarithmic;
        [SerializeField] private AnimationCurve distanceCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        [SerializeField] private AudioMix mix = new AudioMix();

        /// <summary>指定二维播放、固定位置或跟随目标。</summary>
        private enum Placement { Flat, Fixed, Follow }
        /// <summary>保存单个音源当前的播放状态和回调。</summary>
        private sealed class Slot
        {
            public AudioSource source;
            public ulong generation;
            public bool active, paused, started;
            public int startFrame;
            public float gain;
            public AudioBus bus;
            public Placement placement;
            public Transform target;
            public Vector3 position;
            public Action<PlaybackEnd> ended;
        }

        /// <summary>记录同一音频在指定目标上的冷却截止时间。</summary>
        private struct Cooldown
        {
            public AudioClip clip;
            public Transform target;
            public bool following;
            public double until;
        }

        // 前两个槽位分别保留给音乐和语音，首次使用时创建音源。
        private readonly List<Slot> slots = new List<Slot> { new Slot(), new Slot() };
        private readonly List<Cooldown> cooldowns = new List<Cooldown>();
        private ulong serial;
        private bool draining;

        /// <summary>按场景配置决定是否保留根物体。</summary>
        private void Awake()
        {
            if (!persistAcrossScenes) return;
            if (!transform.parent) DontDestroyOnLoad(gameObject);
            else Debug.LogWarning("audiokit needs a root object for scene persistence.", this);
        }

        /// <summary>替换音乐通道并返回本次播放句柄。</summary>
        public PlaybackHandle PlayMusic(AudioClip clip, bool loop = true, float volume = 1f,
            float pitch = 1f, Action<PlaybackEnd> ended = null) =>
            Play(AudioBus.Music, clip, Placement.Flat, default, null, loop, volume, pitch, 0f, ended);

        /// <summary>替换语音通道并返回本次播放句柄。</summary>
        public PlaybackHandle PlayVoice(AudioClip clip, bool loop = false, float volume = 1f,
            float pitch = 1f, Action<PlaybackEnd> ended = null) =>
            Play(AudioBus.Voice, clip, Placement.Flat, default, null, loop, volume, pitch, 0f, ended);

        /// <summary>从音源池播放二维音效。</summary>
        public PlaybackHandle PlaySound(AudioClip clip, bool loop = false, float volume = 1f,
            float pitch = 1f, float minInterval = 0f, Action<PlaybackEnd> ended = null) =>
            Play(AudioBus.Sound, clip, Placement.Flat, default, null, loop, volume, pitch, minInterval, ended);

        /// <summary>在指定世界位置播放空间音效。</summary>
        public PlaybackHandle PlaySoundAt(AudioClip clip, Vector3 position, bool loop = false,
            float volume = 1f, float pitch = 1f, float minInterval = 0f, Action<PlaybackEnd> ended = null) =>
            Play(AudioBus.Sound, clip, Placement.Fixed, position, null, loop, volume, pitch, minInterval, ended);

        /// <summary>让空间音效跟随目标物体。</summary>
        public PlaybackHandle PlaySoundFollow(AudioClip clip, Transform target, bool loop = false,
            float volume = 1f, float pitch = 1f, float minInterval = 0f, Action<PlaybackEnd> ended = null) =>
            Play(AudioBus.Sound, clip, Placement.Follow, default, target, loop, volume, pitch, minInterval, ended);

        /// <summary>检查冷却和加载状态，分配音源并建立新的播放句柄。</summary>
        private PlaybackHandle Play(AudioBus bus, AudioClip clip, Placement placement, Vector3 position,
            Transform target, bool loop, float volume, float pitch, float interval, Action<PlaybackEnd> ended)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || draining || !clip ||
                (placement == Placement.Follow && !target) || clip.loadState == AudioDataLoadState.Failed)
                return default;

            double now = Time.realtimeSinceStartupAsDouble;
            if (interval > 0f && IsCoolingDown(clip, target, now)) return default;
            int index = bus == AudioBus.Music ? 0 : bus == AudioBus.Voice ? 1 : FindSoundSlot();
            if (index < 0) return default;
            if (clip.loadState == AudioDataLoadState.Unloaded && !clip.LoadAudioData()) return default;

            Slot slot = slots[index];
            var previous = Release(slot);
            var source = slot.source;
            if (!source)
            {
                var child = new GameObject(bus + "Source" + index);
                child.transform.SetParent(transform, false);
                source = slot.source = child.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.dopplerLevel = 0f;
            }
            slot.generation = ++serial;
            slot.active = true;
            slot.bus = bus;
            slot.gain = Mathf.Clamp01(volume);
            slot.placement = placement;
            slot.target = target;
            slot.position = placement == Placement.Follow ? target.position : position;
            slot.ended = ended;
            source.transform.position = placement == Placement.Flat ? transform.position : slot.position;
            source.clip = clip;
            source.loop = loop;
            source.pitch = Mathf.Clamp(pitch, 0.01f, 3f);
            source.spatialBlend = placement == Placement.Flat ? 0f : 1f;
            source.minDistance = Mathf.Max(0.01f, minDistance);
            source.maxDistance = Mathf.Max(source.minDistance, maxDistance);
            if (rolloff == AudioRolloffMode.Custom) source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, distanceCurve);
            source.rolloffMode = rolloff;
            ApplyMix(slot);
            if (interval > 0f)
                cooldowns.Add(new Cooldown { clip = clip, target = target, following = target != null, until = now + interval });
            var handle = new PlaybackHandle(this, index, slot.generation);
            if (clip.loadState == AudioDataLoadState.Loaded) StartSource(slot);
            // 先登记新句柄，允许旧播放的回调再次替换它。
            Notify(previous, PlaybackEnd.Replaced);
            return handle;
        }

        /// <summary>优先复用空闲音源，达到并发上限时拒绝新播放。</summary>
        private int FindSoundSlot()
        {
            for (int i = 2; i < slots.Count; i++)
                if (!slots[i].active) return i;
            if (slots.Count - 2 >= maxSoundSources) return -1;
            slots.Add(new Slot());
            return slots.Count - 1;
        }

        /// <summary>按音频和跟随目标判断是否重复触发。</summary>
        private bool IsCoolingDown(AudioClip clip, Transform target, double now)
        {
            foreach (var entry in cooldowns)
                if (entry.until > now && entry.clip == clip && entry.following == (target != null) && entry.target == target)
                    return true;
            return false;
        }

        /// <summary>启动音源并记录首帧，防止同帧误判结束。</summary>
        private static void StartSource(Slot slot)
        {
            slot.source.Play();
            slot.started = true;
            slot.startFrame = Time.frameCount;
        }

        /// <summary>更新空间位置、异步加载、冷却和播放结束状态。</summary>
        private void LateUpdate()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            for (int i = cooldowns.Count - 1; i >= 0; i--)
            {
                var entry = cooldowns[i];
                if (entry.until <= now || (entry.following && !entry.target)) cooldowns.RemoveAt(i);
            }
            for (int i = 0; i < slots.Count; i++)
            {
                Slot slot = slots[i];
                if (!slot.active) continue;
                if (!slot.source || (slot.placement == Placement.Follow && !slot.target))
                {
                    Finish(slot, PlaybackEnd.Stopped);
                    continue;
                }
                if (slot.placement == Placement.Follow) slot.source.transform.position = slot.target.position;
                else if (slot.placement == Placement.Fixed) slot.source.transform.position = slot.position;
                if (!slot.source.clip || slot.source.clip.loadState == AudioDataLoadState.Failed)
                {
                    Finish(slot, PlaybackEnd.LoadFailed);
                    continue;
                }
                if (slot.paused || AudioListener.pause) continue;
                if (!slot.started)
                {
                    if (slot.source.clip.loadState == AudioDataLoadState.Loaded) StartSource(slot);
                }
                else if (Time.frameCount != slot.startFrame && !slot.source.isPlaying)
                    Finish(slot, PlaybackEnd.Completed);
            }
        }

        /// <summary>检查句柄是否仍指向本次播放。</summary>
        internal bool IsCurrent(int index, ulong generation) => index >= 0 && index < slots.Count &&
            slots[index].active && slots[index].generation == generation;

        /// <summary>同步暂停状态，尚未加载的音频延后启动。</summary>
        internal bool SetPaused(int index, bool pause)
        {
            Slot slot = slots[index];
            if (slot.paused == pause || !slot.source) return false;
            slot.paused = pause;
            if (slot.started)
            {
                if (pause) slot.source.Pause();
                else slot.source.UnPause();
            }
            return true;
        }

        /// <summary>停止指定槽位的播放并通知调用方。</summary>
        internal bool Stop(int index)
        {
            Finish(slots[index], PlaybackEnd.Stopped);
            return true;
        }

        /// <summary>停止当前全部音效，保留音乐、语音和回调中新启动的音效。</summary>
        public void StopAllSounds()
        {
            // 回调可能启动新音效，只停止调用前已存在的播放。
            ulong cutoff = serial;
            for (int i = 2; i < slots.Count; i++)
                if (slots[i].active && slots[i].generation <= cutoff) Stop(i);
        }

        /// <summary>清空播放状态并交还结束回调。</summary>
        private static Action<PlaybackEnd> Release(Slot slot)
        {
            if (!slot.active) return null;
            var callback = slot.ended;
            slot.active = slot.paused = slot.started = false;
            slot.ended = null;
            slot.target = null;
            if (slot.source)
            {
                slot.source.Stop();
                slot.source.clip = null;
            }
            return callback;
        }

        /// <summary>释放槽位并通知结束原因。</summary>
        private void Finish(Slot slot, PlaybackEnd reason) => Notify(Release(slot), reason);

        /// <summary>隔离回调异常，避免干扰其他音源。</summary>
        private void Notify(Action<PlaybackEnd> callback, PlaybackEnd reason)
        {
            try { callback?.Invoke(reason); }
            catch (Exception error) { Debug.LogException(error, this); }
        }

        /// <summary>读取通道音量。</summary>
        public float GetVolume(AudioBus bus) => mix.Get(bus).volume;
        /// <summary>读取通道静音状态。</summary>
        public bool GetMuted(AudioBus bus) => mix.Get(bus).muted;

        /// <summary>调整通道音量并更新正在播放的音源。</summary>
        public void SetVolume(AudioBus bus, float volume)
        {
            var level = mix.Get(bus);
            level.volume = Mathf.Clamp01(volume);
            UpdateMix(bus, level);
        }

        /// <summary>切换通道静音并同步到活动音源。</summary>
        public void SetMuted(AudioBus bus, bool muted)
        {
            var level = mix.Get(bus);
            level.muted = muted;
            UpdateMix(bus, level);
        }

        /// <summary>保存通道设置并更新受影响的播放槽位。</summary>
        private void UpdateMix(AudioBus bus, AudioLevel level)
        {
            mix.Set(bus, level);
            foreach (var slot in slots)
                if (slot.active && slot.source && (bus == AudioBus.Master || bus == slot.bus)) ApplyMix(slot);
        }

        /// <summary>将总音量、通道音量和单次增益应用到音源。</summary>
        private void ApplyMix(Slot slot)
        {
            var master = mix.Get(AudioBus.Master);
            var channel = mix.Get(slot.bus);
            slot.source.volume = slot.gain * master.volume * channel.volume;
            slot.source.mute = master.muted || channel.muted;
        }

        /// <summary>应用暂停时保存音量设置。</summary>
        private void OnApplicationPause(bool paused) { if (paused) mix.Flush(); }
        /// <summary>停用期间阻止新播放，释放音源并保存设置。</summary>
        private void OnDisable()
        {
            draining = true;
            try
            {
                foreach (var slot in slots) Finish(slot, PlaybackEnd.Stopped);
                cooldowns.Clear();
                mix.Flush();
            }
            finally { draining = false; }
        }

        /// <summary>销毁管理器创建的音源物体。</summary>
        private void OnDestroy()
        {
            foreach (var slot in slots)
                if (slot.source) Destroy(slot.source.gameObject);
        }
    }
}
