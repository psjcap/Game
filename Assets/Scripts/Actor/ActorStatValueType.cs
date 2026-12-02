/// <summary>
/// ActorStat 테이블(ExcelDataTable/ActorStat.xlsx)의 Type 필드용 enum.
/// 스탯 값의 자료형이며, DefaultValue 문자열을 이 자료형으로 해석한다.
/// </summary>
public enum ActorStatValueType
{
    None = 0,
    Int = 1,
    Long = 2,
    Float = 3,
    Double = 4,
    Bool = 5,
    String = 6,
}
