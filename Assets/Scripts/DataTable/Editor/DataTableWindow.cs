using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// DataTableConfig 편집, 검증, 코드 생성, 데이터 생성, 미사용 코드/데이터 삭제 창. 메뉴 Tools/DataTable. (UI Toolkit)
/// Excel 파일은 ExcelDataTable 폴더의 .xlsx 목록에서 고르고, Sheet는 파일에서 읽은 목록(#으로 시작하는 Sheet 제외)에서 고른다.
/// 코드/데이터 생성은 각 테이블의 토글이 켜진 테이블만 처리한다. 대상은 클라이언트용만. (서버용은 추후 구현)
/// 생성은 파일을 지우지 않는다. 목록에서 삭제한 테이블의 파일은 미사용 코드, 데이터 삭제 버튼으로 지운다. (참조하는 코드가 바로 깨지지 않도록)
/// 목록 구조가 바뀌면(테이블/Sheet 추가·삭제, Excel 변경, Undo) 테이블 목록 View를 다시 만든다. 펼치기/접기는 Sheet 영역만 보이고 숨긴다.
/// </summary>
public class DataTableWindow : EditorWindow
{
    private const string UndoName = "Edit DataTable Config";
    private const string NotSelectedLabel = "(선택)";
    private const string MissingLabelFormat = "(없음) {0}";
    private const float ToggleWidth = 60f;
    private const float ButtonWidth = 50f;
    private const float SheetIndent = 20f;
    private const int MaxMessageLines = 4;
    private const float MessageLineHeight = 34f;                         // HelpBox 한 줄 높이(여백 포함, 대략값)
    private const float ResultMaxHeight = MaxMessageLines * MessageLineHeight;
    private const long StateUpdateIntervalMs = 500;
    private const float ActionButtonHeight = 26f;
    private const float TableListMinHeight = 60f;
    private const string CleanupTitle = "미사용 코드, 데이터 삭제";

    // 버튼 색. 채도를 낮춘 부드러운 색으로, 흰 글자가 잘 보이도록 약간 어둡게 한다.
    private static readonly Color RefreshButtonColor = new Color(0.42f, 0.44f, 0.48f);
    private static readonly Color ValidateButtonColor = new Color(0.50f, 0.44f, 0.60f);
    private static readonly Color CodeButtonColor = new Color(0.36f, 0.48f, 0.64f);
    private static readonly Color DataButtonColor = new Color(0.38f, 0.55f, 0.44f);
    private static readonly Color CleanupButtonColor = new Color(0.64f, 0.40f, 0.40f);

    private DataTableConfig _config;
    private string[] _excelFiles = new string[0];
    private readonly Dictionary<string, SheetCache> _sheetCache = new Dictionary<string, SheetCache>(StringComparer.OrdinalIgnoreCase);

    // 창 상태. 코드 생성 후 도메인 리로드로 창이 다시 만들어져도 유지되도록 직렬화한다.
    [SerializeField] private List<int> _expanded = new List<int>();     // 펼친 테이블 인덱스
    [SerializeField] private bool _hasResult;                           // 마지막 실행 결과가 있는지
    [SerializeField] private bool _resultSucceeded;
    [SerializeField] private string _resultSummary;
    [SerializeField] private List<string> _resultMessages = new List<string>();
    [SerializeField] private float _messageAreaHeight;                  // 창 높이에 실제로 반영한 메시지 영역 높이
    private float _targetMessageAreaHeight;                             // 반영할 메시지 영역 높이 (delayCall에서 반영)
    private bool _windowResizeScheduled;

    private ScrollView _tableScroll;
    private VisualElement _tableList;
    private HelpBox _compilingInfo;
    private HelpBox _excelFolderWarning;
    private VisualElement _messageSpacer;
    private ScrollView _resultArea;
    private VisualElement _resultContent;
    private bool _isCompiling;
    private bool _isExcelFolderMissing;
    private readonly List<VisualElement> _actionButtons = new List<VisualElement>();

    [MenuItem("Tools/DataTable")]
    private static void Open()
    {
        GetWindow<DataTableWindow>("DataTable");
    }

    private void OnEnable()
    {
        Undo.undoRedoPerformed += OnUndoRedo;
    }

    private void OnDisable()
    {
        Undo.undoRedoPerformed -= OnUndoRedo;
    }

    private void OnFocus()
    {
        // Excel 파일 목록이 바뀐 경우에만 다시 만든다. (클릭 중인 컨트롤이 사라지지 않도록)
        if (_tableList != null && RefreshExcelFiles())
            RebuildTables();
    }

    private void OnUndoRedo()
    {
        // Undo는 목록 구조를 바꿀 수 있으므로 View를 다시 만든다.
        if (_tableList != null)
            RebuildTables();
    }

    private void CreateGUI()
    {
        _config = DataTableConfig.LoadOrCreate();
        RefreshExcelFiles();

        VisualElement root = rootVisualElement;
        root.Add(CreateToolbar());
        root.Add(CreateTableHeader());

        // 창 높이가 모자라면 테이블 목록만 줄어들고 스크롤된다. (아래 메시지와 버튼은 줄어들지 않음)
        _tableScroll = new ScrollView(ScrollViewMode.Vertical);
        _tableScroll.style.flexGrow = 1f;
        _tableScroll.style.flexShrink = 1f;
        _tableScroll.style.minHeight = TableListMinHeight;
        _tableList = new VisualElement();
        _tableScroll.Add(_tableList);
        root.Add(_tableScroll);

        root.Add(CreateActionArea());

        // 메시지 영역은 버튼 아래에 둔다. (메시지 유무, 줄 수와 관계없이 버튼 위치가 바뀌지 않도록)
        // 모든 메시지(컴파일 중, Excel 폴더 경고, 실행 결과 요약, 상세 메시지)를 같은 방식(HelpBox)으로 한 스크롤 영역에 넣는다.
        // 레이아웃에는 높이를 직접 정하는 빈 공간(_messageSpacer)만 넣고, 메시지 영역은 그 위에 겹쳐(absolute) 표시한다.
        // 메시지 높이가 바뀌어도 바로 레이아웃이 바뀌지 않고, 창 크기를 바꿀 때 빈 공간 높이도 같이 바꾼다. (한 프레임 움직임 방지)
        // 창이 바뀌기 전 한 프레임 동안은 메시지 아래쪽이 창 밖으로 잘리거나(커질 때) 빈 공간이 남는다(작아질 때). 다른 컴포넌트는 움직이지 않는다.
        _messageSpacer = new VisualElement();
        _messageSpacer.style.height = _messageAreaHeight;
        _messageSpacer.style.overflow = Overflow.Visible;
        root.Add(_messageSpacer);

        _resultArea = new ScrollView(ScrollViewMode.Vertical);
        _resultArea.style.position = Position.Absolute;
        _resultArea.style.left = 0f;
        _resultArea.style.right = 0f;
        _resultArea.style.top = 0f;
        _resultArea.style.maxHeight = ResultMaxHeight;
        _resultArea.style.display = DisplayStyle.None;
        _resultArea.RegisterCallback<GeometryChangedEvent>(OnMessageAreaGeometryChanged);
        _messageSpacer.Add(_resultArea);

        _compilingInfo = new HelpBox("컴파일 중입니다.", HelpBoxMessageType.Info);
        _compilingInfo.style.display = DisplayStyle.None;
        _resultArea.Add(_compilingInfo);

        _excelFolderWarning = new HelpBox(string.Format("Excel 폴더가 없습니다. ({0})", DataTablePaths.ExcelFolderFullPath), HelpBoxMessageType.Warning);
        _excelFolderWarning.style.display = DisplayStyle.None;
        _resultArea.Add(_excelFolderWarning);

        _resultContent = new VisualElement();
        _resultArea.Add(_resultContent);

        // 테이블 목록을 뺀 나머지(툴바, 경고, 헤더, 메시지, 버튼)는 줄어들지 않게 한다.
        // 창 높이가 모자라면 테이블 목록만 줄어들고 스크롤된다.
        foreach (VisualElement child in root.Children())
        {
            if (child != _tableScroll)
                child.style.flexShrink = 0f;
        }

        RebuildTables();
        // 도메인 리로드 전에 표시하던 실행 결과를 다시 보여 준다. (예: 코드 생성 완료 메시지)
        RenderResult();
        UpdateState();
        root.schedule.Execute(UpdateState).Every(StateUpdateIntervalMs);
    }

    #region View

    private Toolbar CreateToolbar()
    {
        Toolbar toolbar = new Toolbar();

        // 현재 Config asset 표시용. 바꿀 수 없도록 비활성 상태로 둔다.
        ObjectField configField = new ObjectField("Config") { objectType = typeof(DataTableConfig), value = _config };
        configField.SetEnabled(false);
        configField.style.width = new Length(100, LengthUnit.Percent);
        configField.style.flexShrink = 0;                     // 줄어들지 않게
        configField.style.paddingLeft = 4;                    // 왼쪽 
        configField.style.paddingRight = 8;                   // 오른쪽
        configField.labelElement.style.minWidth = 0f;
        configField.labelElement.style.width = 50f;
        toolbar.Add(configField);

        return toolbar;
    }

    /// <summary>
    /// 창 아래의 실행 버튼 영역. 버튼마다 색을 달리해서 구분하기 쉽게 한다.
    /// 1줄 : Excel 목록 새로고침, 검증 / 2줄 : 코드 생성, 데이터 생성 / 3줄 : 미사용 코드, 데이터 삭제
    /// </summary>
    private VisualElement CreateActionArea()
    {
        VisualElement area = new VisualElement();
        area.style.flexShrink = 0f;
        area.style.marginTop = 4f;
        area.style.marginBottom = 4f;
        area.style.marginLeft = 4f;
        area.style.marginRight = 4f;

        VisualElement row1 = CreateRow();
        row1.Add(CreateColorButton("Excel 목록 새로고침", RefreshButtonColor, RefreshExcelList));
        row1.Add(CreateActionButton("검증", ValidateButtonColor, RunValidate));
        area.Add(row1);

        VisualElement row2 = CreateRow();
        row2.Add(CreateActionButton("코드 생성", CodeButtonColor, RunGenerateCode));
        row2.Add(CreateActionButton("데이터 생성", DataButtonColor, RunGenerateData));
        area.Add(row2);

        VisualElement row3 = CreateRow();
        row3.Add(CreateActionButton(CleanupTitle, CleanupButtonColor, RunCleanup));
        area.Add(row3);

        return area;
    }

    /// <summary>
    /// 검증/생성/삭제 버튼. 생성 중에 AssetDatabase.Refresh를 하므로 UI 이벤트 처리 밖(delayCall)에서 실행한다.
    /// 컴파일 중에는 비활성화한다.
    /// </summary>
    private Button CreateActionButton(string text, Color color, EditorApplication.CallbackFunction action)
    {
        Button button = CreateColorButton(text, color, () => EditorApplication.delayCall += action);
        _actionButtons.Add(button);
        return button;
    }

    /// <summary>
    /// 배경색이 있는 버튼. 한 줄의 버튼들은 너비를 똑같이 나눈다.
    /// </summary>
    private static Button CreateColorButton(string text, Color color, Action onClick)
    {
        Button button = new Button(onClick) { text = text };
        button.style.flexGrow = 1f;
        button.style.flexBasis = 0f;
        button.style.height = ActionButtonHeight;
        button.style.minHeight = ActionButtonHeight;
        button.style.flexShrink = 0f;
        button.style.backgroundColor = color;
        button.style.color = Color.white;
        button.style.unityFontStyleAndWeight = FontStyle.Bold;
        return button;
    }

    private void RefreshExcelList()
    {
        _sheetCache.Clear();
        RefreshExcelFiles();
        RebuildTables();
    }

    private VisualElement CreateTableHeader()
    {
        VisualElement header = CreateRow();
        header.style.marginTop = 4f;
        header.style.marginLeft = 4f;
        header.style.marginRight = 8f;

        Label title = new Label("테이블");
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.Add(title);

        // 스크롤 영역 밖(헤더)에 두어 테이블이 많아도 항상 보이게 한다.
        Button addTable = new Button(AddTable) { text = "+ 테이블" };
        addTable.style.marginLeft = 6f;
        header.Add(addTable);

        VisualElement space = new VisualElement();
        space.style.flexGrow = 1f;
        header.Add(space);

        Button allCode = new Button(() => SetAll(entry => entry.GenerateCode, (entry, value) => entry.GenerateCode = value)) { text = "코드 전체" };
        allCode.style.width = ToggleWidth + 10f;
        header.Add(allCode);

        Button allData = new Button(() => SetAll(entry => entry.GenerateData, (entry, value) => entry.GenerateData = value)) { text = "데이터 전체" };
        allData.style.width = ToggleWidth + 20f;
        header.Add(allData);

        return header;
    }

    /// <summary>
    /// 테이블 목록 View를 다시 만든다. 목록 구조가 바뀔 때마다 호출한다.
    /// </summary>
    private void RebuildTables()
    {
        _tableList.Clear();
        if (_config == null)
            return;

        for (int i = 0; i < _config.Tables.Count; i++)
            _tableList.Add(CreateTableView(_config.Tables[i], i));
    }

    private VisualElement CreateTableView(DataTableConfig.TableEntry entry, int index)
    {
        VisualElement box = new VisualElement();
        box.style.marginTop = 2f;
        box.style.marginLeft = 4f;
        box.style.marginRight = 4f;
        box.style.paddingTop = 2f;
        box.style.paddingBottom = 2f;
        box.style.paddingLeft = 2f;
        box.style.paddingRight = 2f;
        box.style.backgroundColor = new Color(0f, 0f, 0f, 0.06f);
        SetBorder(box, new Color(0f, 0f, 0f, 0.3f), 1f, 3f);

        bool expanded = _expanded.Contains(index);

        VisualElement header = CreateRow();
        // Foldout의 토글 스타일(작은 삼각형)을 쓴다. 펼치기/접기는 Sheet 영역만 보이고 숨긴다. (View를 다시 만들지 않음)
        VisualElement sheetArea = new VisualElement();
        sheetArea.style.display = expanded ? DisplayStyle.Flex : DisplayStyle.None;

        Toggle foldToggle = new Toggle { value = expanded };
        foldToggle.AddToClassList(Foldout.toggleUssClassName);
        foldToggle.style.marginLeft = 2f;
        foldToggle.style.marginRight = 0f;
        foldToggle.RegisterValueChangedCallback(evt =>
        {
            SetExpanded(index, evt.newValue);
            sheetArea.style.display = evt.newValue ? DisplayStyle.Flex : DisplayStyle.None;
        });
        header.Add(foldToggle);

        // 입력이 끝났을 때(Enter, 포커스 해제) 한 번만 반영한다. (Undo가 글자 단위로 쌓이지 않도록)
        TextField nameField = new TextField { value = entry.Name, isDelayed = true };
        nameField.style.flexGrow = 1f;
        nameField.RegisterValueChangedCallback(evt =>
        {
            string name = (evt.newValue ?? string.Empty).Trim();
            if (name != entry.Name)
                Modify(() => entry.Name = name);
            if (nameField.value != name)
                nameField.SetValueWithoutNotify(name);
        });
        header.Add(nameField);

        Toggle codeToggle = new Toggle { text = "코드", value = entry.GenerateCode };
        codeToggle.style.marginLeft = 6f;
        codeToggle.style.marginRight = 2f;
        codeToggle.RegisterValueChangedCallback(evt => Modify(() => entry.GenerateCode = evt.newValue));
        header.Add(codeToggle);

        Toggle dataToggle = new Toggle { text = "데이터", value = entry.GenerateData };
        dataToggle.style.marginLeft = 6f;
        dataToggle.style.marginRight = 2f;
        dataToggle.RegisterValueChangedCallback(evt => Modify(() => entry.GenerateData = evt.newValue));
        header.Add(dataToggle);

        Button deleteButton = new Button(() => DeleteTable(entry, index)) { text = "삭제" };
        deleteButton.style.width = ButtonWidth;
        header.Add(deleteButton);

        box.Add(header);

        box.Add(sheetArea);

        for (int i = 0; i < entry.Sheets.Count; i++)
            sheetArea.Add(CreateSheetView(entry, i));

        Button addSheet = new Button(() =>
        {
            Modify(() => entry.Sheets.Add(new DataTableConfig.SheetEntry()));
            RebuildTables();
        })
        { text = "+ Sheet" };
        addSheet.style.alignSelf = Align.FlexStart;
        addSheet.style.marginLeft = SheetIndent;
        sheetArea.Add(addSheet);

        return box;
    }

    private VisualElement CreateSheetView(DataTableConfig.TableEntry entry, int index)
    {
        DataTableConfig.SheetEntry sheet = entry.Sheets[index];

        VisualElement row = CreateRow();
        row.style.marginLeft = SheetIndent;

        row.Add(CreatePopup(sheet.ExcelFile, _excelFiles, excelFile =>
        {
            // Excel 파일을 바꾸면 첫 번째 Sheet를 고른다.
            string[] newSheets = GetSheetNames(excelFile, out string _);
            string sheetName = newSheets != null && newSheets.Length > 0 ? newSheets[0] : string.Empty;
            Modify(() =>
            {
                sheet.ExcelFile = excelFile;
                sheet.SheetName = sheetName;
            });
            RebuildTables();
        }));

        string[] sheetNames = GetSheetNames(sheet.ExcelFile, out string error);
        if (error != null)
        {
            Label errorLabel = new Label(error);
            errorLabel.style.flexGrow = 1f;
            errorLabel.style.flexBasis = 0f;
            errorLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
            row.Add(errorLabel);
        }
        else
        {
            row.Add(CreatePopup(sheet.SheetName, sheetNames, sheetName => Modify(() => sheet.SheetName = sheetName)));
        }

        Button removeButton = new Button(() =>
        {
            Modify(() => entry.Sheets.RemoveAt(index));
            RebuildTables();
        })
        { text = "-" };
        removeButton.style.width = 24f;
        row.Add(removeButton);

        return row;
    }

    /// <summary>
    /// options 중 하나를 고르는 DropdownField. 현재 값이 목록에 없으면 "(없음) 값"을 첫 항목으로 넣어 표시한다.
    /// </summary>
    private static DropdownField CreatePopup(string current, string[] options, Action<string> onChanged)
    {
        int index = Array.IndexOf(options, current);
        int offset = 0;
        List<string> choices = new List<string>(options.Length + 1);
        if (index < 0)
        {
            choices.Add(string.IsNullOrEmpty(current) ? NotSelectedLabel : string.Format(MissingLabelFormat, current));
            offset = 1;
        }

        // 메뉴가 '/'를 하위 메뉴로 표시하므로 경로 구분자를 다른 문자로 바꿔 보여 준다.
        foreach (string option in options)
            choices.Add(option.Replace('/', '∕'));

        DropdownField field = new DropdownField(choices, index < 0 ? 0 : index + offset);
        field.style.flexGrow = 1f;
        field.style.flexBasis = 0f;
        field.RegisterValueChangedCallback(_ =>
        {
            int selected = field.index;
            if (selected >= offset && selected - offset < options.Length)
                onChanged(options[selected - offset]);
        });

        return field;
    }

    private static VisualElement CreateRow()
    {
        VisualElement row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        return row;
    }

    private static void SetBorder(VisualElement element, Color color, float width, float radius)
    {
        element.style.borderTopColor = color;
        element.style.borderBottomColor = color;
        element.style.borderLeftColor = color;
        element.style.borderRightColor = color;
        element.style.borderTopWidth = width;
        element.style.borderBottomWidth = width;
        element.style.borderLeftWidth = width;
        element.style.borderRightWidth = width;
        element.style.borderTopLeftRadius = radius;
        element.style.borderTopRightRadius = radius;
        element.style.borderBottomLeftRadius = radius;
        element.style.borderBottomRightRadius = radius;
    }

    /// <summary>
    /// 컴파일 중 표시, 버튼 활성화, Excel 폴더 경고를 갱신한다. (주기적으로 호출)
    /// </summary>
    private void UpdateState()
    {
        bool compiling = EditorApplication.isCompiling;
        _isCompiling = compiling;
        _compilingInfo.style.display = compiling ? DisplayStyle.Flex : DisplayStyle.None;
        foreach (VisualElement button in _actionButtons)
            button.SetEnabled(!compiling);

        _isExcelFolderMissing = !Directory.Exists(DataTablePaths.ExcelFolderFullPath);
        _excelFolderWarning.style.display = _isExcelFolderMissing ? DisplayStyle.Flex : DisplayStyle.None;

        UpdateResultAreaDisplay();
    }

    /// <summary>
    /// 메시지 영역은 보여 줄 메시지가 있을 때만 보인다.
    /// </summary>
    private void UpdateResultAreaDisplay()
    {
        bool visible = _isCompiling || _isExcelFolderMissing || _resultContent.childCount > 0;
        _resultArea.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        // 숨기면 높이 0으로 반영한다. (보일 때는 레이아웃이 계산된 뒤 OnMessageAreaGeometryChanged에서 반영)
        if (!visible)
            ApplyMessageAreaHeight(0f);
    }

    private void OnMessageAreaGeometryChanged(GeometryChangedEvent evt)
    {
        if (_resultArea.resolvedStyle.display == DisplayStyle.None)
            return;

        ApplyMessageAreaHeight(evt.newRect.height);
    }

    /// <summary>
    /// 메시지 영역 높이가 바뀐 만큼 창 높이를 늘리거나 줄인다. (다른 컴포넌트가 위로 밀려 올라가지 않도록)
    /// 마지막으로 반영한 높이는 직렬화해서, 도메인 리로드 후 다시 표시할 때 창이 또 커지지 않게 한다.
    /// 창 크기 변경은 delayCall로 미룬다. UI 레이아웃 계산 중(GeometryChangedEvent)에 position을 바꾸면
    /// Unity가 창 위치를 화면 왼쪽 위(0, 26)로 옮겨 버리기 때문이다. (진단 로그로 확인)
    /// </summary>
    private void ApplyMessageAreaHeight(float height)
    {
        _targetMessageAreaHeight = height;
        if (_windowResizeScheduled)
            return;

        // 바뀐 것이 없으면 예약하지 않는다. (UpdateState가 주기적으로 호출하므로)
        if (Mathf.Abs(height - _messageAreaHeight) < 0.5f)
            return;

        _windowResizeScheduled = true;
        EditorApplication.delayCall += ResizeWindowToTarget;
    }

    /// <summary>
    /// 목표 높이와 실제로 반영한 높이의 차이만큼 창 높이를 바꾼다.
    /// _messageAreaHeight는 여기서만 갱신한다. (예약 후 도메인 리로드로 delayCall이 사라져도
    /// 반영하지 않은 높이 차이가 남아 있어서, 리로드 후 다시 계산할 때 맞춰진다)
    /// </summary>
    private void ResizeWindowToTarget()
    {
        _windowResizeScheduled = false;
        if (this == null)
            return;

        float delta = _targetMessageAreaHeight - _messageAreaHeight;
        if (Mathf.Abs(delta) < 0.5f)
            return;

        // 빈 공간 높이와 창 높이를 같은 업데이트에서 함께 바꾼다. (위쪽 컴포넌트가 움직이지 않도록)
        _messageAreaHeight = _targetMessageAreaHeight;
        _messageSpacer.style.height = _messageAreaHeight;

        // 다른 창에 붙어(docked) 있으면 창 크기를 바꿀 수 없다. (빈 공간만 바뀌어 테이블 목록이 줄어듦)
        if (docked)
            return;

        Rect rect = position;
        rect.height = Mathf.Max(minSize.y, rect.height + delta);
        position = rect;
    }

    /// <summary>
    /// 실행 결과를 저장하고 메시지 영역에 표시한다. 실패하면 콘솔에도 출력한다.
    /// 결과는 직렬화 필드에 저장해서 도메인 리로드 후에도 다시 표시한다.
    /// </summary>
    private void ShowResult(bool succeeded, string summary, IReadOnlyList<string> messages)
    {
        _hasResult = true;
        _resultSucceeded = succeeded;
        _resultSummary = summary;
        _resultMessages.Clear();
        if (messages != null)
            _resultMessages.AddRange(messages);

        RenderResult();
        _resultArea.scrollOffset = Vector2.zero;

        if (!succeeded)
            Debug.LogError(_resultMessages.Count > 0 ? summary + "\n" + string.Join("\n", _resultMessages) : summary);
    }

    /// <summary>
    /// 저장된 실행 결과를 메시지 영역에 표시한다. 상세 메시지도 요약과 같은 HelpBox로 한 줄씩 표시한다.
    /// </summary>
    private void RenderResult()
    {
        _resultContent.Clear();
        if (_hasResult)
        {
            HelpBoxMessageType messageType = _resultSucceeded ? HelpBoxMessageType.Info : HelpBoxMessageType.Error;
            _resultContent.Add(new HelpBox(_resultSummary, messageType));
            foreach (string message in _resultMessages)
                _resultContent.Add(new HelpBox(message, messageType));
        }

        UpdateResultAreaDisplay();
    }

    private void ShowResult(bool succeeded, string summary, DataTableErrors errors)
    {
        ShowResult(succeeded, summary, errors?.Messages);
    }

    #endregion

    #region 편집

    private void AddTable()
    {
        Modify(() => _config.Tables.Add(new DataTableConfig.TableEntry()));
        SetExpanded(_config.Tables.Count - 1, true);
        RebuildTables();
        ScrollTablesToBottom();
    }

    private void SetExpanded(int index, bool expanded)
    {
        if (!expanded)
            _expanded.Remove(index);
        else if (!_expanded.Contains(index))
            _expanded.Add(index);
    }

    /// <summary>
    /// 테이블을 지운 뒤 펼침 상태를 맞춘다. 지운 테이블은 빼고, 뒤쪽 테이블의 인덱스는 하나씩 당긴다.
    /// (펼침 상태는 테이블 인덱스로 저장하므로, 그대로 두면 다른 테이블이 펼쳐진다)
    /// </summary>
    private void RemoveExpandedIndex(int removedIndex)
    {
        _expanded.Remove(removedIndex);
        for (int i = 0; i < _expanded.Count; i++)
        {
            if (_expanded[i] > removedIndex)
                _expanded[i]--;
        }
    }

    /// <summary>
    /// 테이블 목록을 맨 아래(마지막 테이블)까지 스크롤한다.
    /// 새로 만든 View의 레이아웃이 계산된 뒤에 스크롤해야 하므로 GeometryChangedEvent를 한 번 기다린다.
    /// </summary>
    private void ScrollTablesToBottom()
    {
        void OnGeometryChanged(GeometryChangedEvent evt)
        {
            _tableList.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            if (_tableList.childCount > 0)
                _tableScroll.ScrollTo(_tableList[_tableList.childCount - 1]);
        }

        _tableList.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
    }

    private void DeleteTable(DataTableConfig.TableEntry entry, int index)
    {
        string label = string.IsNullOrEmpty(entry.Name) ? "(이름 없음)" : entry.Name;
        if (!EditorUtility.DisplayDialog("테이블 삭제", string.Format("{0} 테이블을 목록에서 삭제할까요?", label), "삭제", "취소"))
            return;

        Modify(() => _config.Tables.RemoveAt(index));
        RemoveExpandedIndex(index);
        RebuildTables();
    }

    /// <summary>
    /// 모든 테이블의 토글을 켠다. 이미 모두 켜져 있으면 모두 끈다.
    /// </summary>
    private void SetAll(Func<DataTableConfig.TableEntry, bool> getter, Action<DataTableConfig.TableEntry, bool> setter)
    {
        bool allOn = _config.Tables.Count > 0;
        foreach (DataTableConfig.TableEntry entry in _config.Tables)
        {
            if (!getter(entry))
            {
                allOn = false;
                break;
            }
        }

        bool value = !allOn;
        Modify(() =>
        {
            foreach (DataTableConfig.TableEntry entry in _config.Tables)
                setter(entry, value);
        });
        RebuildTables();
    }

    /// <summary>
    /// Undo를 기록하고 설정을 바꾼다.
    /// </summary>
    private void Modify(Action action)
    {
        Undo.RecordObject(_config, UndoName);
        action();
        EditorUtility.SetDirty(_config);
    }

    #endregion

    #region 실행

    private void RunValidate()
    {
        if (!PrepareRun())
            return;

        DataTableErrors errors = new DataTableErrors();
        bool succeeded = DataTableBuilder.Validate(_config, errors);
        ShowResult(succeeded, succeeded ? "검증 완료. 오류가 없습니다." : string.Format("검증 실패. 오류 {0}개.", errors.Count), errors);
    }

    private void RunGenerateCode()
    {
        if (!PrepareRun())
            return;

        DataTableErrors errors = new DataTableErrors();
        List<string> notices = new List<string>();
        bool succeeded = DataTableBuilder.GenerateCode(_config, errors, out int tableCount, out int genEnumCount, notices);
        if (succeeded)
            ShowResult(true, string.Format("코드 생성 완료. (테이블 {0}개, GenEnum {1}개) 컴파일 후 사용할 수 있습니다.", tableCount, genEnumCount), notices);
        else
            ShowResult(false, string.Format("코드 생성 실패. 오류 {0}개. 파일은 쓰지 않았습니다.", errors.Count), errors);
    }

    private void RunGenerateData()
    {
        if (!PrepareRun())
            return;

        DataTableErrors errors = new DataTableErrors();
        List<string> notices = new List<string>();
        bool succeeded = DataTableBuilder.GenerateData(_config, errors, out int count, notices);
        if (succeeded)
            ShowResult(true, string.Format("데이터 생성 완료. ({0}개 테이블)", count), notices);
        else
            ShowResult(false, string.Format("데이터 생성 실패. 오류 {0}개. 파일은 쓰지 않았습니다.", errors.Count), errors);
    }


    /// <summary>
    /// 설정에서 삭제한 테이블의 생성 파일(코드, Binary)을 확인 후 지운다.
    /// 생성은 파일을 지우지 않으므로 테이블을 삭제하거나 이름을 바꾼 뒤에 직접 실행한다.
    /// </summary>
    private void RunCleanup()
    {
        if (!PrepareRun())
            return;

        List<string> staleFiles = DataTableBuilder.FindStaleFiles(_config);
        if (staleFiles.Count == 0)
        {
            ShowResult(true, "삭제할 미사용 파일이 없습니다.", (IReadOnlyList<string>)null);
            return;
        }

        const int MaxListCount = 20;
        StringBuilder message = new StringBuilder();
        message.Append("설정에 없는 테이블, " + DataTableBuilder.TargetName + " 필드가 없거나 GenEnum만 있는 테이블, 쓰지 않는 GenEnum의 생성 파일을 지웁니다.\n이 테이블을 참조하는 코드가 있으면 컴파일 에러가 납니다.\n\n");
        for (int i = 0; i < staleFiles.Count && i < MaxListCount; i++)
            message.Append(staleFiles[i]).Append('\n');
        if (staleFiles.Count > MaxListCount)
            message.AppendFormat("외 {0}개\n", staleFiles.Count - MaxListCount);

        if (!EditorUtility.DisplayDialog(CleanupTitle, message.ToString(), "삭제", "취소"))
            return;

        List<string> deletedFiles = DataTableBuilder.Cleanup(_config, staleFiles);
        ShowResult(true, string.Format("미사용 코드, 데이터 삭제 완료. 파일 {0}개를 지웠습니다.", deletedFiles.Count), deletedFiles);
    }

    private bool PrepareRun()
    {
        if (_config == null)
            return false;

        if (EditorApplication.isCompiling)
        {
            ShowResult(false, "컴파일 중에는 실행할 수 없습니다.", (IReadOnlyList<string>)null);
            return false;
        }

        // 입력 중인 이름(isDelayed)이 있으면 포커스를 해제해서 값을 반영한다.
        rootVisualElement.focusController?.focusedElement?.Blur();

        AssetDatabase.SaveAssetIfDirty(_config);
        _sheetCache.Clear();
        return true;
    }

    #endregion

    #region Excel

    /// <summary>
    /// ExcelDataTable 폴더의 .xlsx 파일 목록을 다시 읽는다. (하위 폴더 포함, Excel 임시 파일 ~$ 제외)
    /// 목록이 바뀌었으면 true.
    /// </summary>
    private bool RefreshExcelFiles()
    {
        string root = DataTablePaths.ExcelFolderFullPath;
        List<string> files = new List<string>();
        if (Directory.Exists(root))
        {
            foreach (string path in Directory.GetFiles(root, "*" + DataTablePaths.ExcelExtension, SearchOption.AllDirectories))
            {
                if (Path.GetFileName(path).StartsWith("~$", StringComparison.Ordinal))
                    continue;

                // GetFiles의 패턴은 .xlsx로 시작하는 확장자(.xlsxm 등)도 찾으므로 다시 확인한다.
                if (!string.Equals(Path.GetExtension(path), DataTablePaths.ExcelExtension, StringComparison.OrdinalIgnoreCase))
                    continue;

                files.Add(path.Substring(root.Length + 1).Replace('\\', '/'));
            }
        }

        files.Sort(StringComparer.OrdinalIgnoreCase);
        string[] newFiles = files.ToArray();
        bool changed = !IsSameList(_excelFiles, newFiles);
        _excelFiles = newFiles;
        return changed;
    }

    private static bool IsSameList(string[] a, string[] b)
    {
        if (a.Length != b.Length)
            return false;

        for (int i = 0; i < a.Length; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Excel 파일의 Sheet 이름 목록. (#으로 시작하는 Sheet 제외) 파일이 바뀌면 다시 읽는다.
    /// 읽지 못하면 null을 반환하고 error에 이유를 넣는다.
    /// </summary>
    private string[] GetSheetNames(string excelFile, out string error)
    {
        error = null;
        if (string.IsNullOrEmpty(excelFile))
        {
            error = "Excel 파일을 고르세요.";
            return null;
        }

        string path = DataTablePaths.GetExcelFullPath(excelFile);
        if (!File.Exists(path))
        {
            error = "Excel 파일이 없습니다.";
            return null;
        }

        DateTime writeTime = File.GetLastWriteTimeUtc(path);
        if (_sheetCache.TryGetValue(excelFile, out SheetCache cache) && cache.WriteTime == writeTime)
        {
            error = cache.Error;
            return cache.SheetNames;
        }

        cache = new SheetCache { WriteTime = writeTime };
        try
        {
            List<string> names = new List<string>();
            foreach (string name in XlsxReader.ReadSheetNames(path))
            {
                if (!name.StartsWith("#", StringComparison.Ordinal))
                    names.Add(name);
            }

            cache.SheetNames = names.ToArray();
        }
        catch (Exception e)
        {
            cache.Error = "Excel 파일을 읽지 못했습니다. " + e.Message;
        }

        _sheetCache[excelFile] = cache;
        error = cache.Error;
        return cache.SheetNames;
    }

    private sealed class SheetCache
    {
        public DateTime WriteTime;
        public string[] SheetNames;
        public string Error;
    }

    #endregion
}
