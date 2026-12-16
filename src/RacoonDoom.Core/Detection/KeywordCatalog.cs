namespace RacoonDoom.Core.Detection;

/// <summary>
/// 《어벤져스: 둠스데이》 스포일러 탐지용 키워드, 조합 규칙 및 오탐 방지 제외 목록.
/// </summary>
public static class KeywordCatalog
{
    public static readonly string[] EnglishExclusions =
    [
        "doom eternal",
        "doom: the dark ages",
        "doom the dark ages",
        "doom 2016",
        "doom 64",
        "doom 3",
        "doom ii",
        "doom 2",
        "doom (1993)",
        "doom slayer",
        "doomguy",
        "doom guy",
        "mf doom",
        "metal face doom",
        "doomscrolling",
        "doom scrolling",
        "doomscroll",
        "doomsday clock",
        "doomsday prepper",
        "doomsday preppers",
        "doomsday vault",
        "mount doom",
        "temple of doom",
        "id software",
        "bfg 9000"
    ];

    public static readonly string[] KoreanExclusions =
    [
        "둠 이터널",
        "둠이터널",
        "둠 다크 에이지",
        "둠다크에이지",
        "둠가이",
        "둠 슬레이어",
        "둠슬레이어",
        "둠스크롤링",
        "둠 스크롤링",
        "둠스크롤",
        "운명의 날 시계",
        "지구 종말 시계"
    ];

    public static readonly string[] StandardDirectKorean =
    [
        "둠스데이",
        "듬스데이",
        "둠스대이",
        "듬스대이",
        "어벤져스",
        "어벤저스",
        "어밴져스",
        "어밴저스",
        "닥터 둠",
        "닥터둠",
        "닥터 듬",
        "닥터듬",
        "빅터 폰 둠",
        "폰 둠",
        "라트베리아",
        "라트배리아",
        "시크릿 워즈",
        "시크릿워즈",
        "시크릿 위즈",
        "어벤져스5",
        "어벤져스 5",
        "어벤져스6",
        "어벤져스 6",
        "배틀월드",
        "인커전",
        "인커젼"
    ];

    public static readonly string[] StandardDirectEnglish =
    [
        "doomsday",
        "avengers",
        "doctor doom",
        "dr. doom",
        "dr doom",
        "victor von doom",
        "von doom",
        "latveria",
        "secret wars",
        "battleworld"
    ];

    public static readonly string[] ComboAnchorsKorean =
    [
        "로다주",
        "로버트 다우니",
        "루소 형제",
        "루소형제",
        "안소니 루소",
        "조 루소",
        "토니 스타크",
        "아이언맨",
        "마블"
    ];

    public static readonly string[] ComboAnchorsEnglish =
    [
        "rdj",
        "robert downey",
        "russo brothers",
        "anthony russo",
        "joe russo",
        "tony stark",
        "iron man",
        "marvel",
        "mcu",
        "doom"
    ];

    public static readonly string[] ComboContextsKorean =
    [
        "결말",
        "쿠키영상",
        "쿠키 영상",
        "쿠키",
        "스포일러",
        "스포",
        "유출",
        "루머",
        "사망",
        "죽음",
        "죽는다",
        "부활",
        "정체",
        "반전",
        "엔딩",
        "카메오",
        "등장",
        "출연",
        "예고편",
        "트레일러",
        "줄거리",
        "후기",
        "빌런",
        "최종보스"
    ];

    public static readonly string[] ComboContextsEnglish =
    [
        "ending",
        "post-credit",
        "post credit",
        "mid-credit",
        "mid credit",
        "spoilers",
        "spoiler",
        "leaked",
        "leaks",
        "leak",
        "cameo",
        "plot",
        "twist",
        "dies",
        "death",
        "trailer",
        "rumor",
        "villain"
    ];

    public static readonly string[] IroncladAdditionalKorean =
    [
        "판타스틱4",
        "판타스틱 4",
        "판포",
        "엑스맨",
        "썬더볼츠",
        "마블",
        "멀티버스",
        "스파이더맨",
        "데드풀",
        "울버린",
        "닥터 스트레인지",
        "블랙 팬서",
        "캡틴 아메리카",
        "토르",
        "로키",
        "샹치",
        "앤트맨",
        "스칼렛 위치",
        "매그니토",
        "프로페서 X",
        "리드 리처즈",
        "수 스톰",
        "갤럭투스",
        "센트리",
        "와칸다",
        "로다주",
        "로버트 다우니",
        "루소 형제",
        "루소형제",
        "페드로 파스칼",
        "바네사 커비",
        "조셉 퀸",
        "플로렌스 퓨",
        "세바스찬 스탠",
        "안소니 마키",
        "크리스 헴스워스",
        "톰 히들스턴",
        "베네딕트 컴버배치",
        "크리스 에반스",
        "패트릭 스튜어트",
        "이안 맥켈런",
        "휴 잭맨",
        "라이언 레이놀즈",
        "톰 홀랜드",
        "케빈 파이기"
    ];

    public static readonly string[] IroncladAdditionalEnglish =
    [
        "mcu",
        "marvel",
        "fantastic four",
        "fantastic 4",
        "x-men",
        "xmen",
        "thunderbolts",
        "multiverse",
        "incursion",
        "spider-man",
        "spiderman",
        "deadpool",
        "wolverine",
        "doctor strange",
        "black panther",
        "captain america",
        "thor",
        "loki",
        "shang-chi",
        "ant-man",
        "scarlet witch",
        "magneto",
        "professor x",
        "reed richards",
        "sue storm",
        "galactus",
        "sentry",
        "wakanda",
        "rdj",
        "robert downey",
        "russo brothers",
        "pedro pascal",
        "vanessa kirby",
        "joseph quinn",
        "florence pugh",
        "sebastian stan",
        "anthony mackie",
        "chris hemsworth",
        "tom hiddleston",
        "benedict cumberbatch",
        "chris evans",
        "patrick stewart",
        "ian mckellen",
        "hugh jackman",
        "ryan reynolds",
        "tom holland",
        "kevin feige"
    ];

    public static readonly string[] DcContextTerms =
    [
        "superman",
        "dc comics",
        "justice league",
        "슈퍼맨",
        "저스티스 리그"
    ];

    public static readonly string[] MarvelOverrideTerms =
    [
        "avengers",
        "어벤져스",
        "marvel",
        "마블",
        "mcu",
        "doctor doom",
        "닥터 둠",
        "닥터둠"
    ];
}
