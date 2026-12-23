namespace PhotoTransfer.Media;

/// <summary>사진을 읽어올 폰. 실제 폰(MTP)과 테스트용 가짜 폰(PC 폴더)이 같은 모양으로 동작한다.</summary>
public interface IPhoneSource : IDisposable
{
    /// <summary>폰별 설정을 기억할 고유값 (E6, E11, T1, T2).</summary>
    string DeviceId { get; }
    /// <summary>화면에 보여줄 이름 (E6).</summary>
    string Name { get; }

    /// <summary>사진 폴더를 읽을 수 있는지. 폰이 잠겨 있으면 false (E7).</summary>
    bool IsReadable();

    /// <summary>
    /// 연결을 새로 맺는다. 잠긴 채로 맺은 연결은 잠금을 풀어도 저장공간이 계속 비어 보일 수 있다 (E7).
    /// 실패해도 예외를 내지 않는다. 다음에 다시 부르면 된다.
    /// </summary>
    void Reconnect();

    /// <summary>모든 사진·동영상을 찾는다. 찾는 대로 묶음으로 알려준다 (S2).</summary>
    void Scan(Action<IReadOnlyList<PhoneItem>> onBatch, CancellationToken ct);

    /// <summary>폰이 갖고 있는 작은 썸네일. 없으면 null.</summary>
    byte[]? ReadThumbnail(PhoneItem item);

    /// <summary>원본 파일을 스트림에 쓴다 (복사·미리보기).</summary>
    void Download(PhoneItem item, Stream destination);
}
