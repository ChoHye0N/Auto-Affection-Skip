namespace UI
{
    // 지금 게임에 보이는 화면
    public enum GameScreen
    {
        Unknown,            // 로딩, 전환 중 등
        Lobby,              // 메인화면
        MomotalkOtherTab,   // 모모톡이지만 메시지 탭이 아님
        MessageList,        // 메시지 탭 (선택지나 스토리 버튼이 없음)
        ChatReply,          // 답장 선택지가 있음
        ChatStoryButton,    // 채팅의 "인연 스토리로" 버튼이 있음
        StoryPopup,         // 인연 스토리 입장창
        Story,              // 스토리 재생 중
        SkipDialog,         // 스킵 확인창
        Reward              // 보상 획득
    }

    // 템플릿별 검색 영역(1920x1080 기준)과 임계값
    public sealed record TemplateSpec(string Name, int X, int Y, int Width, int Height, double Threshold);

    public readonly record struct Detection(GameScreen Screen, string Template, ButtonInfo Match);

    public static class ScreenDetector
    {
        // 임계값은 TM_CCOEFF_NORMED 기준. 1323x744 화면 16장에서 있을 때 0.80 이상, 없을 때 0.50 이하였음
        public static readonly TemplateSpec MomotalkIcon = new("momotalk_icon_0", 140, 140, 130, 130, 0.75);
        // 메인화면의 우편함(오른쪽 위)과 미션(왼쪽) 아이콘. 모모톡 아이콘 점수가 기준에 조금 못 미칠 때 메인화면인지 확인하는 보조 기준
        // MABA의 템플릿(Steam 1920x1080 캡처를 1280x720으로 줄여 자른 것)을 1.5배로 키워 1920 기준으로 맞춤
        public static readonly TemplateSpec LobbyMail = new("lobby_mail_icon", 1665, 0, 135, 105, 0.85);
        public static readonly TemplateSpec LobbyMission = new("lobby_mission_icon", 21, 285, 105, 113, 0.85);
        // 보조 기준이 모두 보일 때 모모톡 아이콘으로 인정하는 점수 (아이콘이 없을 때 0.50 이하였음)
        public const double MomotalkIconFallback = 0.55;
        public static readonly TemplateSpec MomotalkLogo = new("momotalk_logo", 190, 140, 310, 80, 0.97);   // 보상 직전/직후의 어두운 로고(0.91~0.96)는 제외
        public static readonly TemplateSpec ListTitle = new("message_list_title", 330, 235, 260, 70, 0.85);   // 메시지 탭의 "안 읽은 메시지" 머리글
        public static readonly TemplateSpec UnreadBox = new("message_count_box", 930, 300, 90, 640, 0.85);
        public static readonly TemplateSpec Reply = new("message_reply_logo_0", 1030, 220, 690, 720, 0.85);
        public static readonly TemplateSpec ChatStory = new("message_story_enter_btn", 1030, 220, 690, 720, 0.85);
        public static readonly TemplateSpec StoryEnter = new("story_enter_btn", 1050, 760, 660, 190, 0.85);
        public static readonly TemplateSpec Menu = new("menu_btn", 1680, 10, 240, 110, 0.85);
        public static readonly TemplateSpec Ok = new("ok_btn", 950, 700, 400, 170, 0.85);
        // 모모톡 왼쪽의 메시지 탭 (1920x1080 기준). 모모톡 창의 배치는 고정이므로 인식 없이 이 위치를 누름
        public const int MessageTabX = 255;
        public const int MessageTabY = 412;

        // 대화(학생과 선생의 채팅) 영역. 이전 이미지와 비교해 대화가 진행 중인지 판단
        public const int ChatX = 1030, ChatY = 220, ChatWidth = 690, ChatHeight = 720;

        public static readonly TemplateSpec Pyroxene = new("pyroxene", 0, 330, 1920, 430, 0.65);           // 보상 띠 전체. 보상 개수에 따라 카드 위치가 달라짐

        // 진단 로그에 점수를 남길 템플릿 (화면 판정에 쓰는 것 전부)
        public static readonly TemplateSpec[] All =
            { MomotalkIcon, LobbyMail, LobbyMission, MomotalkLogo, ListTitle, UnreadBox, Reply, ChatStory, StoryEnter, Menu, Ok, Pyroxene };

        // 위에 겹쳐 뜨는 화면부터 확인
        // point: 1920x1080 기준 좌표를 실제 창 좌표로 바꿔 주는 함수 (없으면 그대로 사용)
        public static Detection Detect(Func<TemplateSpec, ButtonInfo> find, Func<int, int, ButtonInfo>? point = null)
        {
            ButtonInfo match;

            // "확인" 버튼은 다른 창에도 있으므로, 뒤에 스토리의 MENU가 함께 보일 때만 스킵 확인창으로 판단
            if ((match = find(Ok)).found && find(Menu).found) return new(GameScreen.SkipDialog, Ok.Name, match);
            if ((match = find(Pyroxene)).found) return new(GameScreen.Reward, Pyroxene.Name, match);
            if ((match = find(Menu)).found) return new(GameScreen.Story, Menu.Name, match);
            if ((match = find(StoryEnter)).found) return new(GameScreen.StoryPopup, StoryEnter.Name, match);

            if ((match = find(MomotalkLogo)).found)
            {
                ButtonInfo inner;
                if ((inner = find(ChatStory)).found) return new(GameScreen.ChatStoryButton, ChatStory.Name, inner);
                if ((inner = find(Reply)).found) return new(GameScreen.ChatReply, Reply.Name, inner);
                // 메시지 탭은 머리글이 보일 때만 인정. 아니면 메시지 탭을 눌러야 하는 다른 탭
                if ((inner = find(ListTitle)).found) return new(GameScreen.MessageList, ListTitle.Name, inner);

                var tab = point?.Invoke(MessageTabX, MessageTabY)
                    ?? new ButtonInfo { x = MessageTabX, y = MessageTabY, found = true };
                return new(GameScreen.MomotalkOtherTab, "message_tab_position", tab);
            }

            if ((match = find(MomotalkIcon)).found) return new(GameScreen.Lobby, MomotalkIcon.Name, match);

            // 모모톡 아이콘이 기준에 조금 못 미쳐도(창 크기, 그래픽 설정 차이) 메인화면의 다른 아이콘 두 개가 모두 보이면
            // 메인화면으로 보고, 낮춘 기준으로 찾은 모모톡 아이콘 위치를 누름. 아이콘을 아예 찾지 못하면 누르지 않음
            if (find(LobbyMail).found && find(LobbyMission).found &&
                (match = find(MomotalkIcon with { Threshold = MomotalkIconFallback })).found)
            {
                return new(GameScreen.Lobby, $"{MomotalkIcon.Name}+보조", match);
            }

            return new(GameScreen.Unknown, "", default);
        }
    }
}
