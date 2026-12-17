using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    public partial class Lobby3DManager
    {
        private const string SocialApi = "/social";
        private enum SocialTab { Rooms, World, Friends, Inbox }

        [Serializable] private class Person { public string id, name, username; public bool online; public int lastSeenMinutesAgo = -1; }
        [Serializable] private class RoomListing { public string id; public int chapter; public Person host; }
        [Serializable] private class WorldMessage { public string id, text; public Person person; }
        [Serializable] private class WorldFeed { public RoomListing[] rooms; public WorldMessage[] messages; }
        [Serializable] private class FriendshipStats { public int matchesPlayed, wins; public float winRate; }
        [Serializable] private class Friendship { public Person person; public string status; public bool incoming; public FriendshipStats stats; }
        [Serializable] private class Ticket { public string id, kind, roomId, status, updatedAt; public bool incoming; public Person person; }
        [Serializable] private class SocialInbox { public Friendship[] friendships; public Ticket[] tickets; public bool roomOpen; }
        [Serializable] private class PersonResult { public Person person; }
        [Serializable] private class RoomAccess { public string code; }
        [Serializable] private class RoomPresence { public string id, code, unityHostId; public int chapter; public bool open; }
        [Serializable] private class TicketRequest { public string kind, roomId, personId; }
        [Serializable] private class Decision { public bool accept; }
        [Serializable] private class MessageRequest { public string text; }
        [Serializable] private class SocialError { public string message; }

        private GameObject m_SocialModal;
        private TMP_InputField m_SocialInput;
        private TMP_Text m_SocialActionLabel;
        private TMP_Text m_SocialStatus;
        private Button m_InboxShortcut;
        private ScrollRect m_SocialScroll;
        private SocialTab m_SocialTab;
        private SocialInbox m_SocialInbox;
        private WorldFeed m_WorldFeed;
        private Person m_FoundPerson;
        private string m_InboxJson, m_WorldJson, m_PublishedState;
        private string m_PublishedRoom;
        private bool m_SocialRefreshing, m_SocialActing, m_RoomConnecting;
        private bool m_SocialLoadFailed;
        private Button[] m_SocialTabs;
        private float m_NextPresenceUpdate;
        private Task m_PresenceUpdate;
        private readonly HashSet<string> m_AutoJoinAttempted = new HashSet<string>();

        private void SetupSocial()
        {
            var topLeft = new Vector2(0f, 1f);
            var bottomRight = new Vector2(1f, 0f);
            var bottomCenter = new Vector2(.5f, 0f);
            var shortcuts = SocialRect(lobbyCanvas.transform, "social-shortcuts", bottomCenter, bottomCenter,
                new Vector2(-209f, 20f), new Vector2(209f, 66f));
            SocialButton(shortcuts, "world-button", "THẾ GIỚI", 0, 0, 132, () => OpenSocial(SocialTab.World));
            SocialButton(shortcuts, "friends-button", "BẠN BÈ", 142, 0, 126, () => OpenSocial(SocialTab.Friends));
            m_InboxShortcut = SocialButton(shortcuts, "inbox-button", "YÊU CẦU", 278, 0, 140, () => OpenSocial(SocialTab.Inbox));

            var overlay = SocialRect(lobbyCanvas.transform, "social-popup", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            m_SocialModal = overlay.gameObject;
            SocialImage(overlay, new Color(0f, 0f, 0f, .68f));
            var panel = SocialRect(overlay, "social-panel", new Vector2(.5f, .5f), new Vector2(.5f, .5f),
                new Vector2(-380f, -336f), new Vector2(380f, 336f));
            SocialImage(panel, SaveDialogBg);
            var heading = SocialText(panel, "social-title", 25f);
            heading.text = "KẾT NỐI NGƯỜI CHƠI";
            PlaceTop(heading.rectTransform, 24, 14, 500, 42);
            SocialButton(panel, "social-close", "ĐÓNG", 646, 14, 90, () => m_SocialModal.SetActive(false));
            m_SocialTabs = new[] {
                SocialButton(panel, "rooms-tab", "TÌM PHÒNG", 24, 65, 170, () => OpenSocial(SocialTab.Rooms)),
                SocialButton(panel, "world-tab", "THẾ GIỚI", 204, 65, 170, () => OpenSocial(SocialTab.World)),
                SocialButton(panel, "friends-tab", "BẠN BÈ", 384, 65, 170, () => OpenSocial(SocialTab.Friends)),
                SocialButton(panel, "inbox-tab", "YÊU CẦU", 564, 65, 172, () => OpenSocial(SocialTab.Inbox))
            };

            m_SocialStatus = SocialText(panel, "social-status", 16f);
            m_SocialStatus.color = SaveMutedText;
            PlaceTop(m_SocialStatus.rectTransform, 24, 112, 712, 36);
            var scroll = SocialRect(panel, "social-scroll", Vector2.zero, Vector2.one, new Vector2(24, 80), new Vector2(-24, -154));
            SocialImage(scroll, new Color(.028f, .041f, .06f));
            m_SocialScroll = scroll.gameObject.AddComponent<ScrollRect>();
            scroll.gameObject.AddComponent<RectMask2D>();
            var content = SocialRect(scroll, "social-rows", topLeft, Vector2.one, Vector2.zero, Vector2.zero);
            content.pivot = topLeft;
            m_SocialScroll.viewport = scroll;
            m_SocialScroll.content = content;
            m_SocialScroll.horizontal = false;
            m_SocialScroll.movementType = ScrollRect.MovementType.Clamped;
            m_SocialScroll.scrollSensitivity = 35f;

            var composer = SocialRect(panel, "social-composer", Vector2.zero, Vector2.right, new Vector2(24, 22), new Vector2(-160, 64));
            SocialImage(composer, new Color(.1f, .13f, .18f));
            m_SocialInput = composer.gameObject.AddComponent<TMP_InputField>();
            var textArea = SocialRect(composer, "input-viewport", Vector2.zero, Vector2.one, new Vector2(12, 2), new Vector2(-12, -2));
            textArea.gameObject.AddComponent<RectMask2D>();
            var inputText = SocialText(textArea, "text", 17f);
            var placeholder = SocialText(textArea, "placeholder", 17f);
            placeholder.color = SaveMutedText;
            m_SocialInput.textViewport = textArea;
            m_SocialInput.textComponent = inputText;
            m_SocialInput.placeholder = placeholder;
            m_SocialInput.targetGraphic = composer.GetComponent<Image>();
            m_SocialInput.onSubmit.AddListener(_ => SubmitSocial());
            var action = MenuButtonFactory.CreateAnchored(panel, "social-submit", "", new Vector2(124, 42), bottomRight, new Vector2(-24, 22), true);
            action.onClick.AddListener(SubmitSocial);
            m_SocialActionLabel = action.GetComponentInChildren<TMP_Text>();
            if (m_PlayerNameLabel != null) m_SocialActionLabel.font = m_PlayerNameLabel.font;
            m_SocialModal.SetActive(false);
            InvokeRepeating(nameof(PollSocial), 0f, 5f);
        }

        private static RectTransform SocialRect(Transform parent, string name, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            return rect;
        }

        private static Image SocialImage(RectTransform rect, Color color)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private TextMeshProUGUI SocialText(Transform parent, string name, float size)
        {
            var text = CreateSaveText(parent, name, size, TextAlignmentOptions.MidlineLeft);
            text.richText = false;
            text.overflowMode = TextOverflowModes.Truncate;
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
            return text;
        }

        private Button SocialButton(Transform parent, string id, string label, float x, float y, float width, Action action)
        {
            var button = MenuButtonFactory.CreateAnchored(parent, id, label, new Vector2(width, 42),
                new Vector2(0f, 1f), new Vector2(x, -y));
            var text = button.GetComponentInChildren<TMP_Text>();
            if (m_PlayerNameLabel != null) text.font = m_PlayerNameLabel.font;
            button.onClick.AddListener(() => { UISoundManager.PlayClick(); action(); });
            return button;
        }

        private void OpenSocial(SocialTab tab)
        {
            if (m_SocialModal == null) return;
            if (!ApiClient.IsLoggedIn)
            {
                ShowToast("Hãy đăng nhập để sử dụng kênh Thế giới và Bạn bè.");
                return;
            }
            if (!m_SocialModal.activeSelf || m_SocialTab != tab)
            {
                m_SocialTab = tab;
                m_FoundPerson = null;
                m_SocialInput.SetTextWithoutNotify("");
                m_SocialStatus.text = "";
            }
            m_SocialModal.transform.SetAsLastSibling();
            m_SocialModal.SetActive(true);
            RenderSocial(resetScroll: true);
            PollSocial();
        }

        private void ObserveSocialRoom(Lobby lobby)
        {
            if (!ApiClient.IsLoggedIn || !m_IsHost || lobby.HostId != LocalLobbyPlayerId || !lobby.IsPrivate ||
                m_StartingGame || m_GoingHome || m_PresenceUpdate?.IsCompleted == false) return;
            int chapter = lobby.Data.TryGetValue("campaignScene", out var scene) ? CampaignProgress.Level(scene.Value) : 1;
            var state = JsonUtility.ToJson(new RoomPresence {
                id = lobby.Id, code = lobby.LobbyCode, unityHostId = lobby.HostId, chapter = Mathf.Clamp(chapter, 1, 3),
                open = lobby.AvailableSlots > 0 && !lobby.IsLocked &&
                       (!lobby.Data.TryGetValue("status", out var status) || status.Value == "Waiting")
            });
            if (state == m_PublishedState && Time.unscaledTime < m_NextPresenceUpdate) return;
            m_PublishedRoom = lobby.Id;
            m_PresenceUpdate = PublishSocialRoomAsync(state);
        }

        private async Task PublishSocialRoomAsync(string state)
        {
            // Set the interval before sending so a failed API also retries at the normal cadence.
            m_PublishedState = state;
            m_NextPresenceUpdate = Time.unscaledTime + 9f;
            try { await ApiClient.PutAsync(SocialApi + "/room", state); }
            catch (Exception) { }
        }

        private async Task RemoveSocialRoomAsync()
        {
            var room = m_PublishedRoom;
            if (string.IsNullOrEmpty(room)) return;
            m_PublishedRoom = m_PublishedState = null;
            if (m_PresenceUpdate != null) await m_PresenceUpdate;
            try { await ApiClient.DeleteAsync(SocialApi + "/room/" + Uri.EscapeDataString(room)); }
            catch (Exception) { } // Room presence also expires when the host stops publishing it.
        }

        private async void PollSocial()
        {
            if (!ApiClient.IsLoggedIn || m_SocialRefreshing || m_SocialActing || m_GoingHome) return;
            m_SocialRefreshing = true;
            bool showWorld = m_SocialModal.activeSelf && (m_SocialTab == SocialTab.Rooms || m_SocialTab == SocialTab.World);
            var inboxTask = ApiClient.GetAsync(SocialApi + "/inbox");
            var worldTask = showWorld ? ApiClient.GetAsync(SocialApi + "/world") : Task.FromResult(m_WorldJson);
            try
            {
                await Task.WhenAll(inboxTask, worldTask);
                if (!this || m_SocialActing || !isActiveAndEnabled) return;
                string inbox = await inboxTask;
                string world = await worldTask;
                bool changed = inbox != m_InboxJson || world != m_WorldJson;
                m_InboxJson = inbox;
                m_WorldJson = world;
                m_SocialInbox = JsonUtility.FromJson<SocialInbox>(inbox);
                if (!string.IsNullOrEmpty(world)) m_WorldFeed = JsonUtility.FromJson<WorldFeed>(world);
                if (m_SocialLoadFailed) m_SocialStatus.text = "";
                m_SocialLoadFailed = false;
                int count = CountSocialNotifications();
                SetButtonText(m_InboxShortcut, count == 0 ? "YÊU CẦU" : $"YÊU CẦU ({count})");
                if (changed && m_SocialModal.activeSelf) RenderSocial();
                TryEnterApprovedRequest();
            }
            catch (Exception ex)
            {
                if (this && m_SocialModal.activeSelf && !m_SocialLoadFailed)
                {
                    m_SocialLoadFailed = true;
                    if (string.IsNullOrEmpty(m_SocialStatus.text))
                        m_SocialStatus.text = "Chưa tải được dữ liệu. Hệ thống sẽ thử lại.";
                    Debug.LogWarning($"[LobbySocial] Refresh failed: {ex.Message}");
                }
            }
            finally { m_SocialRefreshing = false; }
        }

        private int CountSocialNotifications()
        {
            int count = 0;
            foreach (var friend in m_SocialInbox?.friendships ?? Array.Empty<Friendship>())
                if (friend.status == "pending" && friend.incoming) count++;
            foreach (var ticket in m_SocialInbox?.tickets ?? Array.Empty<Ticket>())
                if ((ticket.incoming && ticket.status == "pending") ||
                    (!ticket.incoming && ticket.kind == "request" && ticket.status != "pending") ||
                    (ticket.incoming && ticket.kind == "invite" && ticket.status == "accepted")) count++;
            return count;
        }

        private void TryEnterApprovedRequest()
        {
            if (InRoom || m_RoomConnecting || m_GoingHome || m_StartingGame ||
                m_SaveBusy || m_SaveDialog?.activeSelf == true || m_JoinCodePanel?.activeSelf == true ||
                m_TutorialDialogPanel?.activeSelf == true) return;
            foreach (var ticket in m_SocialInbox?.tickets ?? Array.Empty<Ticket>())
            {
                if (ticket.incoming || ticket.kind != "request" || ticket.status != "accepted" ||
                    !m_AutoJoinAttempted.Add(ticket.id + "|" + ticket.updatedAt)) continue;
                SocialAction(() => UseRoomTicket("/tickets/" + Uri.EscapeDataString(ticket.id)));
                break;
            }
        }

        private void RenderSocial(bool resetScroll = false)
        {
            bool world = m_SocialTab == SocialTab.World;
            bool friends = m_SocialTab == SocialTab.Friends;
            for (int i = 0; i < m_SocialTabs.Length; i++) SetSelected(m_SocialTabs[i], i == (int)m_SocialTab);
            m_SocialInput.gameObject.SetActive(world || friends);
            m_SocialActionLabel.transform.parent.gameObject.SetActive(world || friends);
            m_SocialInput.characterLimit = world ? 240 : 64;
            ((TMP_Text)m_SocialInput.placeholder).text = world ? "Nhắn tin vào kênh Thế giới" : "Nhập tên đăng nhập để tìm bạn";
            m_SocialActionLabel.text = world ? "GỬI" : "TÌM BẠN";
            float previousScroll = m_SocialScroll.verticalNormalizedPosition;
            ClearScroll(m_SocialScroll);
            float y = 8;
            switch (m_SocialTab)
            {
                case SocialTab.Rooms: RenderRooms(ref y); break;
                case SocialTab.World: RenderWorld(ref y); break;
                case SocialTab.Friends: RenderFriends(ref y); break;
                case SocialTab.Inbox: RenderInbox(ref y); break;
            }
            m_SocialScroll.content.sizeDelta = new Vector2(0, y);
            UISoundManager.BindUGuiButtons(m_SocialScroll.content);
            Canvas.ForceUpdateCanvases();
            m_SocialScroll.verticalNormalizedPosition = resetScroll ? (world ? 0f : 1f) : Mathf.Clamp01(previousScroll);
        }

        private Transform SocialRow(ref float y, string label, float height = 54f, float labelWidth = 410f)
        {
            var row = SocialRect(m_SocialScroll.content, "social-row", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            PlaceTop(row, 8, y, 696, height);
            SocialImage(row, new Color(.075f, .10f, .143f));
            var text = SocialText(row, "row-label", 17);
            PlaceTop(text.rectTransform, 12, 4, labelWidth, height - 8);
            text.text = label;
            y += height + 6;
            return row;
        }

        private bool InRoom => !string.IsNullOrEmpty(m_CurrentLobbyId);
        private bool CanInvite => InRoom && m_IsHost && m_SocialInbox?.roomOpen == true;

        private void RenderRooms(ref float y)
        {
            var rooms = m_WorldFeed?.rooms ?? Array.Empty<RoomListing>();
            if (rooms.Length == 0)
                SocialRow(ref y, m_WorldFeed == null ? "Đang tải phòng…" : "Chưa có phòng đang chờ người chơi.");
            foreach (var room in rooms)
            {
                var row = SocialRow(ref y, $"{room.host.name}   •   Màn {room.chapter}   •   1/2 người");
                if (room.host.id == ApiClient.UserId) continue;
                Ticket existing = Array.Find(m_SocialInbox?.tickets ?? Array.Empty<Ticket>(),
                    ticket => ticket.kind == "request" && !ticket.incoming && ticket.roomId == room.id);
                var request = SocialButton(row, "request-join", existing == null ? "XIN VÀO" : "ĐÃ GỬI", 425, 6, 120,
                    () => SendTicket("request", room.id, room.host.id));
                request.interactable = !InRoom && existing == null;
                AddFriendButton(row, room.host, 552, 6);
            }
        }

        private void RenderWorld(ref float y)
        {
            var messages = m_WorldFeed?.messages ?? Array.Empty<WorldMessage>();
            if (messages.Length == 0)
                SocialRow(ref y, m_WorldFeed == null ? "Đang tải tin nhắn…" : "Chưa có tin nhắn trong kênh.");
            foreach (var message in messages)
            {
                var row = SocialRow(ref y, $"{message.person.name}\n{message.text}",
                    message.text.Length > 130 ? 156 : 110);
                if (message.person.id == ApiClient.UserId) continue;
                if (CanInvite) SocialButton(row, "invite", "MỜI CHƠI", 425, 8, 120,
                    () => SendTicket("invite", m_CurrentLobbyId, message.person.id));
                AddFriendButton(row, message.person, 552, 8);
            }
        }

        private void RenderFriends(ref float y)
        {
            if (m_FoundPerson != null)
            {
                var row = SocialRow(ref y, $"{m_FoundPerson.name}   @{m_FoundPerson.username}");
                AddFriendButton(row, m_FoundPerson, 552, 6);
            }
            var friends = m_SocialInbox?.friendships ?? Array.Empty<Friendship>();
            bool hasFriends = false;
            var accepted = new List<Friendship>();
            foreach (var friend in friends) if (friend.status == "accepted") accepted.Add(friend);
            // Online friends first, then the most recently seen.
            accepted.Sort((a, b) => a.person.online != b.person.online ? (a.person.online ? -1 : 1)
                : SeenRank(a.person).CompareTo(SeenRank(b.person)));
            foreach (var friend in accepted)
            {
                hasFriends = true;
                var row = SocialRow(ref y, $"{friend.person.name}   @{friend.person.username}", 72f, 300f);
                var name = row.Find("row-label") as RectTransform;
                if (name != null) PlaceTop(name, 12, 5, 300, 27);
                AddPresence(row, friend.person);
                AddFriendStats(row, friend.stats);
                if (CanInvite) SocialButton(row, "invite-friend", "MỜI CHƠI", 552, 15, 132,
                    () => SendTicket("invite", m_CurrentLobbyId, friend.person.id));
            }
            if (!hasFriends) SocialRow(ref y, "Chưa có bạn bè.");
        }

        private static int SeenRank(Person person) => person.lastSeenMinutesAgo < 0 ? int.MaxValue : person.lastSeenMinutesAgo;

        private static readonly Color OnlineColor = new Color(.35f, .92f, .53f);
        private static readonly Color OfflineColor = new Color(.55f, .6f, .68f);
        private static readonly Color FriendStatColor = new Color(1f, .72f, .18f);

        private void AddPresence(Transform row, Person person)
        {
            var color = person.online ? OnlineColor : OfflineColor;
            var dot = SocialRect(row, "presence-dot", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            PlaceTop(dot, 322, 15, 10, 10);
            SocialImage(dot, color).raycastTarget = false;
            var label = SocialText(row, "presence-label", 15f);
            PlaceTop(label.rectTransform, 340, 4, 205, 32);
            label.color = color;
            label.text = PresenceText(person);
        }

        private void AddFriendStats(Transform row, FriendshipStats stats)
        {
            bool hasStats = stats != null;
            int matches = Mathf.Max(0, stats?.matchesPlayed ?? 0);
            // The backend owns the aggregation rules; display its rounded percentage verbatim.
            int percent = hasStats ? Mathf.RoundToInt(Mathf.Clamp(stats.winRate, 0f, 100f)) : 0;

            var badge = SocialRect(row, "matches-icon", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            PlaceTop(badge, 12, 39, 25, 22);
            var badgeImage = SocialImage(badge, new Color(FriendStatColor.r, FriendStatColor.g, FriendStatColor.b, .12f));
            badgeImage.raycastTarget = false;
            var outline = badge.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(FriendStatColor.r, FriendStatColor.g, FriendStatColor.b, .7f);
            outline.effectDistance = new Vector2(1f, -1f);
            var icon = SocialText(badge, "matches-icon-label", 10f);
            icon.alignment = TextAlignmentOptions.Center;
            icon.fontStyle = FontStyles.Bold;
            icon.color = FriendStatColor;
            icon.text = "2P";

            var matchesLabel = SocialText(row, "matches-label", 14f);
            PlaceTop(matchesLabel.rectTransform, 45, 35, 100, 30);
            matchesLabel.color = hasStats ? FriendStatColor : SaveMutedText;
            matchesLabel.text = hasStats ? $"{matches} trận" : "— trận";

            var separator = SocialRect(row, "stats-separator", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            PlaceTop(separator, 150, 42, 2, 14);
            SocialImage(separator, new Color(1f, 1f, 1f, .18f)).raycastTarget = false;

            var winRateLabel = SocialText(row, "win-rate-label", 14f);
            PlaceTop(winRateLabel.rectTransform, 163, 35, 175, 30);
            winRateLabel.color = SaveMutedText;
            winRateLabel.text = hasStats ? $"Tỉ lệ thắng {percent}%" : "Tỉ lệ thắng —";
        }

        private static string PresenceText(Person person)
        {
            if (person.online) return "Đang online";
            int minutes = person.lastSeenMinutesAgo;
            if (minutes < 0) return "Offline";
            if (minutes < 1) return "Offline vừa xong";
            if (minutes < 60) return $"Offline {minutes} phút";
            if (minutes < 24 * 60)
            {
                int hours = minutes / 60, rest = minutes % 60;
                return rest == 0 ? $"Offline {hours} giờ" : $"Offline {hours} giờ {rest} phút";
            }
            return $"Offline {minutes / (24 * 60)} ngày";
        }

        private void RenderInbox(ref float y)
        {
            foreach (var friend in m_SocialInbox?.friendships ?? Array.Empty<Friendship>())
            {
                if (friend.status != "pending") continue;
                var row = SocialRow(ref y, friend.incoming ? $"{friend.person.name} muốn kết bạn" : $"Đã gửi lời kết bạn tới {friend.person.name}");
                if (friend.incoming)
                    DecisionButtons(row, accept => SocialAction(() => Decide("/friends/" + friend.person.id, accept)));
            }
            foreach (var ticket in m_SocialInbox?.tickets ?? Array.Empty<Ticket>())
            {
                string path = "/tickets/" + Uri.EscapeDataString(ticket.id);
                if (ticket.status == "pending")
                {
                    string subject = ticket.kind == "request" ? "yêu cầu vào phòng" : "lời mời chơi";
                    var row = SocialRow(ref y, ticket.incoming
                        ? $"{ticket.person.name} gửi {subject}" : $"Đang chờ {ticket.person.name} · {subject}");
                    if (ticket.incoming)
                        DecisionButtons(row, accept => SocialAction(async () =>
                        {
                            await Decide(path, accept);
                            if (accept && ticket.kind == "invite") await UseRoomTicket(path);
                        }), ticket.kind == "request" || !InRoom);
                }
                else if (ticket.status == "accepted" && ticket.incoming == (ticket.kind == "invite"))
                {
                    string label = ticket.kind == "request"
                        ? $"{ticket.person.name} đã duyệt yêu cầu của bạn"
                        : $"Bạn đã nhận lời mời của {ticket.person.name}";
                    var row = SocialRow(ref y, label);
                    var enter = SocialButton(row, "enter-approved-room", "VÀO PHÒNG", 552, 6, 132,
                        () => SocialAction(() => UseRoomTicket(path)));
                    enter.interactable = !InRoom;
                }
                else if (ticket.status == "declined" && !ticket.incoming)
                {
                    var row = SocialRow(ref y, $"{ticket.person.name} đã từ chối");
                    SocialButton(row, "dismiss-ticket", "ĐÓNG", 552, 6, 132, () => SocialAction(() => ApiClient.DeleteAsync(SocialApi + path)));
                }
            }
            if (y == 8) SocialRow(ref y, "Bạn chưa có yêu cầu hoặc lời mời nào.");
        }

        private void DecisionButtons(Transform row, Action<bool> decide, bool canAccept = true)
        {
            var approve = SocialButton(row, "accept", "ĐỒNG Ý", 434, 6, 120, () => decide(true));
            approve.interactable = canAccept;
            var decline = SocialButton(row, "decline", "TỪ CHỐI", 563, 6, 121, () => decide(false));
            DrawDecisionMark(approve.transform, true, new Color(.35f, .92f, .53f));
            DrawDecisionMark(decline.transform, false, new Color(1f, .42f, .40f));
        }

        private static void DrawDecisionMark(Transform button, bool check, Color color)
        {
            for (int stroke = 0; stroke < 2; stroke++)
            {
                float length = check && stroke == 0 ? 8f : 14f;
                float x = check ? (stroke == 0 ? 17f : 24f) : 21f;
                float height = check ? (stroke == 0 ? -2f : 0f) : 0f;
                var rect = SocialRect(button, "decision-mark", new Vector2(0f, .5f), new Vector2(0f, .5f),
                    new Vector2(x - length / 2, height - 1.5f), new Vector2(x + length / 2, height + 1.5f));
                rect.localRotation = Quaternion.Euler(0, 0, stroke == 0 ? -45f : 45f);
                SocialImage(rect, color).raycastTarget = false;
            }
        }

        private void AddFriendButton(Transform row, Person person, float x, float y)
        {
            var existing = Array.Find(m_SocialInbox?.friendships ?? Array.Empty<Friendship>(), friend => friend.person.id == person.id);
            string label = existing?.status == "accepted" ? "BẠN BÈ" : existing != null ? "ĐANG CHỜ" : "KẾT BẠN";
            var button = SocialButton(row, "add-friend", label, x, y, 132, () =>
                SocialAction(() => ApiClient.PostAsync(SocialApi + "/friends/" + person.id, "{}"), "Đã gửi lời kết bạn."));
            button.interactable = existing == null && person.id != ApiClient.UserId;
        }

        private void SubmitSocial()
        {
            var value = m_SocialInput.text.Trim();
            if (value.Length == 0) return;
            if (m_SocialTab == SocialTab.World)
            {
                SocialAction(async () =>
                {
                    await ApiClient.PostAsync(SocialApi + "/world", JsonUtility.ToJson(new MessageRequest { text = value }));
                    if (this && m_SocialTab == SocialTab.World) m_SocialInput.SetTextWithoutNotify("");
                });
            }
            else if (m_SocialTab == SocialTab.Friends)
            {
                SocialAction(async () =>
                {
                    var json = await ApiClient.GetAsync(SocialApi + "/people?username=" + Uri.EscapeDataString(value));
                    if (!this || m_SocialTab != SocialTab.Friends) return;
                    m_FoundPerson = JsonUtility.FromJson<PersonResult>(json).person;
                    RenderSocial(resetScroll: true);
                    if (m_FoundPerson == null) m_SocialStatus.text = "Không tìm thấy người chơi.";
                });
            }
        }

        private void SendTicket(string kind, string roomId, string personId)
        {
            if (kind == "request" ? InRoom || m_RoomConnecting : !CanInvite) return;
            SocialAction(() => ApiClient.PostAsync(SocialApi + "/tickets",
                JsonUtility.ToJson(new TicketRequest { kind = kind, roomId = roomId, personId = personId })),
                kind == "request" ? "Đã gửi yêu cầu vào phòng." : "Đã gửi lời mời chơi.");
        }

        private static Task Decide(string path, bool accept) =>
            ApiClient.PutAsync(SocialApi + path, JsonUtility.ToJson(new Decision { accept = accept }));

        private async Task UseRoomTicket(string path)
        {
            if (InRoom || m_RoomConnecting) return;
            var json = await ApiClient.GetAsync(SocialApi + path + "/access");
            if (!this) return;
            var access = JsonUtility.FromJson<RoomAccess>(json);
            if (await JoinRoomByCodeAsync(access.code)) await ApiClient.DeleteAsync(SocialApi + path);
            else if (this) m_SocialStatus.text = "Chưa vào được phòng. Phòng có thể đã đầy hoặc đã đóng.";
        }

        private async void SocialAction(Func<Task> action, string success = "")
        {
            if (m_SocialActing) return;
            m_SocialActing = true;
            m_SocialLoadFailed = false;
            m_SocialStatus.text = "Đang xử lý…";
            try
            {
                await action();
                if (this && (m_SocialStatus.text == "Đang xử lý…" || m_SocialStatus.text == GameLocalization.Tr("Đang xử lý…"))) m_SocialStatus.text = success;
            }
            catch (Exception error)
            {
                if (this)
                {
                    string message = null;
                    if (error is ApiException api && !string.IsNullOrEmpty(api.ResponseBody))
                    {
                        try { message = JsonUtility.FromJson<SocialError>(api.ResponseBody)?.message; }
                        catch (ArgumentException) { }
                    }
                    m_SocialStatus.text = message ?? "Thao tác thất bại. Hãy thử lại.";
                }
            }
            finally
            {
                m_SocialActing = false;
                if (this && isActiveAndEnabled) PollSocial();
            }
        }
    }
}
