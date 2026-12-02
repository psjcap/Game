# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 프로젝트 개요

Unity 6 (에디터 `6000.6.11f1`) 기반 게임 프로젝트이며, 아직 초기 골격 단계다. 렌더 파이프라인은 URP(`com.unity.render-pipelines.universal` 17.6.0), 입력은 새 Input System(`com.unity.inputsystem`), UI는 uGUI를 사용한다. 스크립트는 C# 9.0 / .NET Framework 4.7.1 프로필로 컴파일된다.

## 빌드 / 실행

- 별도의 빌드 스크립트, 테스트(asmdef / Test Framework), 린터는 아직 없다. 컴파일과 실행은 Unity 에디터에서 한다.
- `*.csproj`와 `Game.sln`은 Unity가 자동 생성하므로 직접 수정하지 않는다. IDE는 Rider(`.idea/`)를 사용한다.
- 작업 환경이 WSL이고 Unity 에디터는 Windows 쪽에서 실행된다. 최종 컴파일 오류는 에디터 콘솔이나 `Logs/Editor.log`에서 확인한다.
- 코드 작성 후 컴파일 검증(`dotnet build` 등으로 따로 빌드해 보는 것)은 하지 않는다. 컴파일 확인은 사용자가 Unity 에디터에서 한다.
- 버전 관리 대상이 아닌 Unity 생성 폴더: `Library/`, `Temp/`, `Logs/`, `obj/`, `UserSettings/`.

## 작업 규칙

- 저장소(git) 접근은 사용자 허가를 받은 뒤에만 한다. 커밋, 푸시, 브랜치 생성·변경, stash, reset, checkout 등 저장소 상태를 바꾸는 명령은 매번 먼저 허가를 구한다.
- 저장소 관련 작업(커밋, 푸시, PR 등)은 사용자가 요청하기 전에는 먼저 제안하거나 권하지 않는다. 작업을 마친 뒤 커밋 여부를 묻는 안내도 하지 않는다.
- 스크립트 파일 생성 시 줄바꿈은 CR/LF로 쓴다. 기존 스크립트를 수정할 때도 CR/LF를 유지한다.

## 폴더 구조 규칙

Unity 기본 템플릿 구조와 다르게 구성되어 있다.

- `Assets/Scripts/` — 게임 코드. 별도 asmdef가 없어 `Assembly-CSharp`로 컴파일되고, 경로 중간에 `Editor` 폴더가 있는 스크립트만 `Assembly-CSharp-Editor`로 컴파일된다. 기능별로 폴더를 나누고 에디터 코드는 그 기능 폴더 아래 `Editor/`에 둔다(예: `ActorState/Editor/`).
- `Assets/Datas/Scenes/<씬이름>/<씬이름>.unity` — 씬은 씬마다 폴더를 만들어 둔다. 메인 씬은 `Assets/Datas/Scenes/GameMain/GameMain.unity`.
- `Assets/Datas_Bundle/` — 이름으로 보아 AssetBundle로 묶을 데이터용 폴더(현재 비어 있음).
- `Assets/Resources/` — `Resources.Load`로 읽는 에셋.
- `Assets/Graphics/` — 그래픽 에셋.
- `Assets/Settings/` — URP 에셋(PC/Mobile 렌더러를 각각 둠), Volume Profile, `InputSystem_Actions.inputactions`.

## 유틸 함수 작성 규칙

유틸 함수는 `Assets/Scripts/Utils/`의 정적 클래스 중 성격에 맞는 곳에 추가한다. 새 유틸 클래스를 만들거나 다른 스크립트에 헬퍼를 흩어 두지 않는다.

- `StringUtil.cs` — 문자열 관련 함수
- `TransformUtil.cs` — Unity 객체(`Transform`, `GameObject`, `Component` 등) 관련 함수
- `GenericUtil.cs` — 제네릭 컬렉션(`List`, `Dictionary`, `HashSet` 등) 관련 함수. 인자는 가능한 한 공통 상위 타입(예: `IReadOnlyCollection<T>`)으로 받고, 공통 상위 타입이 나뉠 때만 오버로드를 추가한다. 확장 메서드(`this`)로 작성한다.

## 주석 규칙

XML 문서 주석의 `<summary>`는 내용이 한 줄이어도 한 줄로 쓰지 않는다. 여는 태그, 내용, 닫는 태그를 각각 다른 줄에 쓴다.

```csharp
/// <summary>
/// 시작 시간(초).
/// </summary>
```

## 설계 문서 규칙

기능별 설계 문서는 `Design/<기능>.md`에 둔다(예: `Design/DataTable.md`). 줄바꿈은 CR/LF로 쓴다. 문서는 다음 세 섹션으로 작성한다.

- `### 설계` — 기능의 요구사항과 규칙. 제목에 기능 이름을 붙여도 된다(예: `### DataTable 설계`).
- `### 구현` — 실제 코드의 파일 구성, 세부 규칙, 코드에만 있던 결정과 그 이유, 알려진 동작. 코드를 작성하거나 수정할 때 같은 작업 안에서 함께 갱신한다.
- `### TODO` — 추후 작업할 내용.

섹션 사이에는 빈 줄과 구분선(`---`)을 넣는다.

## State Timeline 에디터

Unity Timeline과 비슷한 UI의 독립 편집 창(UI Toolkit). 메뉴 `Tools/State Editor/Timeline`. Save/Load는 아직 없고, 창이 메모리상의 `TimelineData`(`HideFlags.DontSave`)를 편집한다.

- **데이터** (`Assets/Scripts/ActorState/`, 런타임 어셈블리): `TimelineData`(ScriptableObject 루트) → `TrackGroup`(중첩 가능) / `TrackData`(Group 밖에도 올 수 있음) → `ClipData`. 모두 `TimelineElement`(GUID `Id`, `Name`)를 상속한다. 다형성 보존을 위해 리스트는 모두 `[SerializeReference]`다. `ClipData` 기능은 상속 클래스로 추가한다(매개변수 없는 public 생성자 필요). 상속 클래스는 `TypeCache`로 자동 수집되어 Add Clip 메뉴와 인스펙터에 바로 나타난다.
- **시간**: 내부 저장은 항상 초(`float`)이다. 초 / 30fps / 60fps 표시와 스냅은 에디터의 `TimelineViewState`에서만 변환한다.
- **블렌딩**: 블렌드 길이는 저장하지 않는다. 같은 Track에서 이웃 Clip이 겹친 구간을 `TrackData.RefreshBlends()`가 계산해 `ClipData.BlendIn/BlendOut`(NonSerialized)에 넣는다. 그래서 역직렬화(Undo, 인스펙터 수정) 후 `TimelineData.OnAfterDeserialize`에서 다시 계산한다. Clip이 다른 Clip을 완전히 덮거나 세 Clip이 겹치는 배치는 `TrackData.IsValidLayout()`이 거부한다.
- **Lock / Mute / Solo**: `TimelineItem`의 `#if UNITY_EDITOR` 전용 필드다(빌드에 없음). 상위 Group 상태까지 반영한 판정은 항상 `TimelineData.IsLocked()`(에디터 전용)와 `IsActive()`(빌드에서는 항상 true)로 한다. 재생/미리보기처럼 Track을 동작시키는 코드는 `IsActive()`가 false인 Track을 건너뛰어야 한다. 에디터의 편집 경로는 모두 `TimelineWindow.CanEdit()/CanDelete()`로 lock을 검사한다(lock/mute/solo 전환과 접기/펴기는 예외). 하위에 lock된 항목이 있는 Group은 삭제할 수 없다.
- **에디터** (`Assets/Scripts/ActorState/Editor/TimelineWindow/`, `Editor` 폴더라 에디터 어셈블리): 모든 데이터 변경은 `TimelineWindow`의 편집 메서드를 거친다(`Undo.RecordObject` → 변경 → `CommitChange`가 View 재생성). 줌/스크롤처럼 위치만 바뀌면 `RefreshLayout()`만 호출한다. 선택은 객체 참조가 아니라 ID로 유지한다(Undo 후 `SerializeReference` 객체가 새로 만들어지기 때문). 인스펙터 패널은 ID로 SerializedProperty 경로를 만들어 `PropertyField`를 그린다. 그래서 Clip 리스트를 시간 순으로 재정렬하지 않는다(경로가 바뀌기 때문). Clip 드래그 중에는 `IsClipDragging`으로 View 재생성을 막는다.
