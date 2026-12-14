using AuctionRemake.Data;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI.Lobby
{
    /// <summary>大厅选择角色和对局查看技能共用弹窗，查看期间不改变大厅选择。</summary>
    [DisallowMultipleComponent]
    public sealed class CharacterSelectionUIManager : MonoBehaviour
    {
        /// <summary>关联已有卡片和拍卖能力，名称、头像直接取自卡片。</summary>
        [System.Serializable]
        private sealed class Character
        {
            public int id;
            public Button card;
            public Text nameLabel;
            public Image portrait;
            public Sprite[] alternatePortraits = System.Array.Empty<Sprite>();
            public Image ring;
            public string faction;
            public CharacterSkillDefinition skill;
        }

        [SerializeField] private Character[] characters;
        [SerializeField] private int defaultIndex;
        [SerializeField] private Text characterName;
        [SerializeField] private Text faction;
        [SerializeField] private Text skillName;
        [SerializeField] private Text description;
        [SerializeField] private Image lobbyAvatar;
        [SerializeField] private Text title;
        [SerializeField] private GameObject characterList;
        [SerializeField] private GameObject confirmButton;
        [SerializeField] private GameObject inspectionFrame;
        [SerializeField] private Image inspectionPortrait;

        private bool inspecting;
        private string selectionTitle;
        private int selectionOrder;
        private int selectedIndex;
        private int previewIndex;
        public int SelectedId => characters[selectedIndex].id;
        internal event System.Action<int> SelectionRequested;

        /// <summary>按固定角色编号查找配置，网络身份不依赖卡片排列或昵称。</summary>
        private Character FindCharacter(int id) => System.Array.Find(characters, item => item.id == id);

        /// <summary>主头像占用编号零，备用头像按配置顺序排列，未知角色不可选。</summary>
        internal int PortraitCount(int id)
        {
            var item = FindCharacter(id);
            return item == null ? 0 : 1 + item.alternatePortraits.Length;
        }

        /// <summary>按服务端确定的角色和头像编号读取本地图片，缺少备用图时显示主头像。</summary>
        internal Sprite PortraitOf(int id, int variant)
        {
            var item = FindCharacter(id);
            if (item == null) return null;
            if (variant > 0 && variant <= item.alternatePortraits.Length && item.alternatePortraits[variant - 1])
                return item.alternatePortraits[variant - 1];
            return item.portrait.sprite;
        }

        /// <summary>由主界面在大厅首次显示前绑定卡片，弹窗未激活时也能设置默认头像。</summary>
        internal void Initialize()
        {
            selectionTitle = title.text;
            selectionOrder = GetComponent<Canvas>().sortingOrder;
            for (int i = 0; i < characters.Length; i++)
            {
                int index = i;
                characters[i].card.onClick.AddListener(() => Preview(index));
            }
            selectedIndex = defaultIndex;
            lobbyAvatar.sprite = characters[selectedIndex].portrait.sprite;
        }

        /// <summary>每次打开从上次确认的角色开始，放弃此前未确认的预览。</summary>
        public void Open()
        {
            if (inspecting) return;
            Preview(selectedIndex);
            gameObject.SetActive(true);
        }

        /// <summary>仅展示本局该席的公开角色信息，使用服务端分配的头像版本。</summary>
        internal void Inspect(int id, int variant)
        {
            var current = FindCharacter(id);
            if (current == null) return;
            inspecting = true;
            title.text = "角色技能";
            characterList.SetActive(false);
            confirmButton.SetActive(false);
            inspectionPortrait.sprite = PortraitOf(id, variant);
            inspectionFrame.SetActive(true);
            ShowDetails(current);
            // 高于结算和技能提示，低于退出确认弹窗。
            GetComponent<Canvas>().sortingOrder = 85;
            gameObject.SetActive(true);
        }

        /// <summary>关闭、断线或切换场景时恢复大厅布局和原有层级。</summary>
        internal void Close()
        {
            gameObject.SetActive(false);
            if (!inspecting) return;
            inspecting = false;
            title.text = selectionTitle;
            GetComponent<Canvas>().sortingOrder = selectionOrder;
            inspectionFrame.SetActive(false);
            characterList.SetActive(true);
            confirmButton.SetActive(true);
        }

        /// <summary>切换卡片高亮和右侧技能说明，保留大厅原有选择。</summary>
        private void Preview(int index)
        {
            if (inspecting) return;
            previewIndex = index;
            for (int i = 0; i < characters.Length; i++)
            {
                var item = characters[i];
                bool active = i == index;
                item.ring.color = active ? skillName.color : new Color32(117, 110, 99, 255);
                item.ring.rectTransform.sizeDelta = Vector2.one * (active ? 156 : 150);
                item.nameLabel.color = active ? skillName.color : characterName.color;
            }
            ShowDetails(characters[index]);
        }

        /// <summary>从大厅卡片和技能配置读取公开名称、阵营与技能描述。</summary>
        private void ShowDetails(Character current)
        {
            characterName.text = current.nameLabel.text;
            faction.text = current.faction;
            skillName.text = current.skill != null ? current.skill.SkillName : "";
            description.text = current.skill != null ? current.skill.Description : "";
        }

        /// <summary>点击确定才提交角色，联机时等待房间同步结果。</summary>
        public void Confirm()
        {
            if (inspecting || !gameObject.activeSelf) return;
            SelectionRequested?.Invoke(characters[previewIndex].id);
            Close();
        }

        /// <summary>同步本席确认的角色，回到大厅后继续使用该角色。</summary>
        internal void ApplySelection(int id)
        {
            int index = System.Array.FindIndex(characters, item => item.id == id);
            if (index < 0) return;
            selectedIndex = index;
            lobbyAvatar.sprite = characters[index].portrait.sprite;
        }
    }
}
