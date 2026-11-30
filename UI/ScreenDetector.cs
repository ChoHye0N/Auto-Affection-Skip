namespace UI
{
    // 지금 게임에 보이는 화면
    public enum GameScreen
    {
        Unknown,            // 로딩, 전환 중 등
        Lobby,              // 메인화면
        MomotalkOtherTab,   // 모모톡이지만 메시지 탭이 아님
        MessageList,        // 메시지 탭 (입력 중 표시와 선택지가 없음)
        ChatTyping,         // 학생이 입력 중 (···)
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
        public static readonly TemplateSpec MomotalkLogo = new("momotalk_logo", 190, 140, 310, 80, 0.97);   // 보상 직전/직후의 어두운 로고(0.91~0.96)는 제외
        public static readonly TemplateSpec MessageTab = new("message_icon", 180, 330, 150, 170, 0.90);     // 탭 위치 확인용 (배지 숫자는 비교에서 제외)
        public static readonly TemplateSpec ListTitle = new("message_list_title", 330, 235, 260, 70, 0.85);   // 메시지 탭의 "안 읽은 메시지" 머리글
        public static readonly TemplateSpec UnreadBox = new("message_count_box", 930, 300, 90, 640, 0.85);
        public static readonly TemplateSpec Reply = new("message_reply_logo_0", 1030, 220, 690, 720, 0.85);
        public static readonly TemplateSpec ChatStory = new("message_story_enter_btn", 1030, 220, 690, 720, 0.85);
        public static readonly TemplateSpec Typing = new("message_typing", 1030, 220, 690, 720, 0.82);       // 점 애니메이션 전 구간 0.89 이상, 그 외 0.74 이하
        public static readonly TemplateSpec StoryEnter = new("story_enter_btn", 1050, 760, 660, 190, 0.85);
        public static readonly TemplateSpec Menu = new("menu_btn", 1680, 10, 240, 110, 0.85);
        public static readonly TemplateSpec Ok = new("ok_btn", 950, 700, 400, 170, 0.85);
        public static readonly TemplateSpec Pyroxene = new("pyroxene", 0, 330, 1920, 430, 0.65);           // 보상 띠 전체. 보상 개수에 따라 카드 위치가 달라짐

        // 위에 겹쳐 뜨는 화면부터 확인
        public static Detection Detect(Func<TemplateSpec, ButtonInfo> find)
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
                if ((inner = find(Typing)).found) return new(GameScreen.ChatTyping, Typing.Name, inner);
                // 메시지 탭은 머리글이 보일 때만 인정. 아니면 메시지 탭을 눌러야 하는 다른 탭
                if ((inner = find(ListTitle)).found) return new(GameScreen.MessageList, ListTitle.Name, inner);
                if ((inner = find(MessageTab)).found) return new(GameScreen.MomotalkOtherTab, MessageTab.Name, inner);
                return new(GameScreen.Unknown, "", default);
            }

            if ((match = find(MomotalkIcon)).found) return new(GameScreen.Lobby, MomotalkIcon.Name, match);

            return new(GameScreen.Unknown, "", default);
        }
    }
}
