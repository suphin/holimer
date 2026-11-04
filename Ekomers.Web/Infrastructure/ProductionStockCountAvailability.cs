namespace Ekomers.Web.Infrastructure;

/// <summary>Warehouse counting is suspended while historical stock discrepancies are reconciled.</summary>
public static class ProductionStockCountAvailability
{
    public static bool IsEnabled => false;
    public const string Message = "Depo sayımı geçici olarak kullanıma kapatılmıştır. Yeni sayım girişi ve sayımı sonuçlandırma işlemleri yapılamaz. Mevcut taslaklar ve geçmiş sayım kayıtları korunmaktadır.";
}
