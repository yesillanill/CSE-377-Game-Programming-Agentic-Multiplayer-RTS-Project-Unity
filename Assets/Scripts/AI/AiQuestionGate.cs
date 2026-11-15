namespace RTS.AI
{
    /// <summary>
    /// AI'a soru sorma kapısı: süre tabanlı bekleme (cooldown) YOKTUR. Yalnızca bir istek sürerken (cevap beklenirken)
    /// yeni soru engellenir; cevap veya hata gelince hemen yeni soru sorulabilir.
    /// </summary>
    public sealed class AiQuestionGate
    {
        public bool IsWaitingForAnswer { get; private set; }

        /// <summary>Yeni soru başlatılabiliyorsa kapıyı kapatır ve true döner; bir istek sürüyorsa false.</summary>
        public bool TryBegin()
        {
            if (IsWaitingForAnswer) return false;
            IsWaitingForAnswer = true;
            return true;
        }

        /// <summary>Cevap veya hata geldiğinde çağrılır; bir sonraki soru hemen sorulabilir.</summary>
        public void Complete()
        {
            IsWaitingForAnswer = false;
        }
    }
}
