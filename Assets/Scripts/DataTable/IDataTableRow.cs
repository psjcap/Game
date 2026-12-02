/// <summary>
/// 생성된 DataTable class(행 class)가 구현하는 인터페이스. DataTableReader가 Binary에서 행을 읽을 때 쓴다.
/// 생성 class는 명시적 인터페이스 구현으로 만들어서, 외부에서는 필드 getter만 보이게 한다.
/// 추후 서버와 공유할 수 있도록 UnityEngine에 의존하지 않는다.
/// </summary>
public interface IDataTableRow
{
    /// <summary>
    /// 스키마 해시. Binary 헤더의 값과 비교한다.
    /// </summary>
    uint SchemaHash { get; }

    /// <summary>
    /// Binary에서 한 행을 읽어 필드를 채운다.
    /// </summary>
    void Read(DataTableReader reader);
}
