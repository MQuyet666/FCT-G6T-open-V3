# Fix: System.ObjectDisposedException trong Mainform

## Vấn đề

Lỗi `System.ObjectDisposedException` xảy ra khi truy cập `RichTextBox` (txtLog) đã bị dispose:

```
System.ObjectDisposedException
Message=Cannot access a disposed object.
Object name: 'System.Windows.Forms.RichTextBox'.
at System.Windows.Forms.RichTextBox.get_TextLength()
at System.Windows.Forms.TextBoxBase.AppendText(String text)
at FCT.G6T.Presentation.Forms.Mainform.AppendLog(String message)
at FCT.G6T.Presentation.Forms.Mainform.HandleProgressLog(String message)
at System.Progress`1.InvokeHandlers(Object state)
```

## Nguyên nhân gốc rễ

### 1. Race Condition giữa Form Disposal và Async Callbacks

**Luồng xảy ra lỗi:**

1. User đóng form → `OnFormClosing` được gọi
2. `base.OnFormClosing(e)` dispose form và tất cả controls (bao gồm `txtLog`)
3. Tuy nhiên, các **async tasks** vẫn đang chạy trong background:
   - RFP Flash Automation (`FlashAndVerifyAsync`)
   - Device Test Services (`RunStartSequenceAsync`)
   - Camera operations
4. Các tasks này sử dụng `Progress<string>(HandleProgressLog)` để report progress
5. `Progress<T>` callbacks được queue trên UI thread (SynchronizationContext)
6. Khi callback `HandleProgressLog` được thực thi:
   - Gọi `AppendLog(message)`
   - Cố gắng truy cập `txtLog.AppendText()`
   - **txtLog đã bị dispose** → `ObjectDisposedException`

### 2. Thiếu Guard Clauses

Các phương thức UI không kiểm tra trạng thái disposal:
- `AppendLog()` - truy cập `txtLog` trực tiếp
- `HandleProgressLog()` - gọi nhiều phương thức UI khác
- `SetTestRunning()`, `SetTestPassed()`, `SetTestFailed()` - truy cập LED và Label controls
- `UpdateButtonRoiIndicators()` - truy cập `_cameraPreview`

### 3. CancellationToken không đủ nhanh

Mặc dù `OnFormClosing` cancel `_testCts`, nhưng:
- Progress callbacks có thể đã được queued trên UI thread
- Form disposal xảy ra trước khi callbacks được xử lý
- Không có delay để cho async operations phản ứng với cancellation

## Giải pháp đã áp dụng

### 1. Thêm Guard Clauses cho tất cả phương thức UI

**Pattern chung:**
```csharp
private void MethodName(...)
{
    // Guard against disposed or closing form
    if (IsDisposed || Disposing || !IsHandleCreated)
        return;

    if (InvokeRequired)
    {
        try
        {
            BeginInvoke(() => MethodName(...));
        }
        catch (ObjectDisposedException)
        {
            // Form was disposed - silently ignore
        }
        return;
    }

    // Check individual controls
    if (control.IsDisposed || !control.IsHandleCreated)
        return;

    // Safe to access control
    control.Property = value;
}
```

### 2. Cải thiện `AppendLog()`

**Trước:**
```csharp
private void AppendLog(string message)
{
    if (txtLog.InvokeRequired)
    {
        txtLog.Invoke(() => AppendLog(message));
        return;
    }

    var lines = message.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
    foreach (var line in lines)
    {
        txtLog.AppendText($"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
    }

    txtLog.ScrollToCaret();
}
```

**Sau:**
```csharp
private void AppendLog(string message)
{
    // Guard against disposed or closing form
    if (IsDisposed || Disposing || !IsHandleCreated)
        return;

    if (txtLog.InvokeRequired)
    {
        try
        {
            txtLog.BeginInvoke(() => AppendLog(message));
        }
        catch (ObjectDisposedException)
        {
            // Form was disposed while queuing - silently ignore
        }
        return;
    }

    // Double-check control state on UI thread
    if (txtLog.IsDisposed || !txtLog.IsHandleCreated)
        return;

    try
    {
        var lines = message.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
        foreach (var line in lines)
        {
            txtLog.AppendText($"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        }

        txtLog.ScrollToCaret();
    }
    catch (ObjectDisposedException)
    {
        // Control was disposed during operation - silently ignore
    }
}
```

**Cải tiến:**
- ✅ Kiểm tra `IsDisposed`, `Disposing`, `IsHandleCreated` của form
- ✅ Sử dụng `BeginInvoke` thay vì `Invoke` để tránh blocking
- ✅ Wrap `BeginInvoke` trong try-catch để handle disposal
- ✅ Double-check control state trên UI thread
- ✅ Wrap AppendText trong try-catch để handle race condition

### 3. Cải thiện `HandleProgressLog()`

```csharp
private void HandleProgressLog(string message)
{
    // Guard against disposed or closing form
    if (IsDisposed || Disposing || !IsHandleCreated)
        return;

    // ... rest of logic
}
```

### 4. Cải thiện `SetTestRunning()`, `SetTestPassed()`, `SetTestFailed()`

```csharp
private void SetTestPassed(string testName)
{
    if (IsDisposed || Disposing || !IsHandleCreated)
        return;

    if (InvokeRequired)
    {
        try
        {
            BeginInvoke(() => SetTestPassed(testName));
        }
        catch (ObjectDisposedException)
        {
            // Form was disposed - silently ignore
        }
        return;
    }

    if (_testStatusLeds.TryGetValue(testName, out var led))
    {
        if (!led.IsDisposed && led.IsHandleCreated)
            led.BackColor = Color.Lime;
    }

    if (_testStatusLabels.TryGetValue(testName, out var status))
    {
        if (!status.IsDisposed && status.IsHandleCreated)
        {
            status.Text = "PASS";
            status.ForeColor = Color.Green;
        }
    }
}
```

### 5. Cải thiện `OnFormClosing()`

**Trước:**
```csharp
protected override void OnFormClosing(FormClosingEventArgs e)
{
    _hardwareTraceService.TraceReceived -= OnHardwareTrace;
    _hardwareTraceService.Stop();
    _testCts?.Cancel();
    _testCts?.Dispose();
    _testCts = null;
    _comPortRefreshTimer.Stop();
    _comPortRefreshTimer.Dispose();
    _cameraPreview?.StopPreview();
    (_cameraPreviewService as IDisposable)?.Dispose();
    base.OnFormClosing(e);
}
```

**Sau:**
```csharp
protected override void OnFormClosing(FormClosingEventArgs e)
{
    // Unsubscribe from events first to prevent new callbacks
    _hardwareTraceService.TraceReceived -= OnHardwareTrace;
    _hardwareTraceService.Stop();
    
    // Cancel all running async operations
    _testCts?.Cancel();
    
    // Give async operations a moment to respond to cancellation
    // This helps prevent queued Progress callbacks from executing after disposal
    System.Threading.Thread.Sleep(100);
    
    _testCts?.Dispose();
    _testCts = null;
    
    _comPortRefreshTimer.Stop();
    _comPortRefreshTimer.Dispose();
    
    _cameraPreview?.StopPreview();
    (_cameraPreviewService as IDisposable)?.Dispose();
    
    base.OnFormClosing(e);
}
```

**Cải tiến:**
- ✅ Thêm comment giải thích từng bước
- ✅ Thêm `Thread.Sleep(100)` sau khi cancel để cho async operations thời gian phản ứng
- ✅ Giảm khả năng Progress callbacks được execute sau khi dispose

### 6. Cải thiện `UpdateButtonRoiIndicators()`

```csharp
private void UpdateButtonRoiIndicators(string message)
{
    // Guard against disposed or closing form
    if (IsDisposed || Disposing || !IsHandleCreated || _cameraPreview == null)
        return;

    // ... rest of logic
}
```

## Kết quả

### Trước khi fix:
- ❌ `ObjectDisposedException` khi đóng form trong khi test đang chạy
- ❌ Application crash hoặc unhandled exception
- ❌ Không thể đóng form một cách graceful

### Sau khi fix:
- ✅ Không còn `ObjectDisposedException`
- ✅ Form đóng gracefully ngay cả khi async operations đang chạy
- ✅ Progress callbacks được ignore an toàn nếu form đã disposed
- ✅ Tất cả UI updates được bảo vệ bởi guard clauses

## Best Practices được áp dụng

1. **Defensive Programming**: Luôn kiểm tra disposal state trước khi truy cập controls
2. **BeginInvoke vs Invoke**: Sử dụng `BeginInvoke` để tránh deadlock và blocking
3. **Try-Catch cho Invoke**: Wrap invoke calls trong try-catch để handle disposal
4. **Double-Check Pattern**: Kiểm tra state cả trước và sau khi invoke
5. **Graceful Degradation**: Silently ignore UI updates nếu form đã disposed
6. **Cancellation Grace Period**: Cho async operations thời gian để respond trước khi dispose

## Testing

Để test fix này:

1. **Scenario 1: Đóng form trong khi test đang chạy**
   - Start test (Button/Smoke/Heat device)
   - Ngay lập tức đóng form
   - ✅ Không có exception, form đóng gracefully

2. **Scenario 2: Đóng form trong khi RFP flash đang chạy**
   - Start test với RFP flash automation
   - Đóng form trong khi flash đang progress
   - ✅ Không có exception

3. **Scenario 3: Đóng form trong khi camera đang detect**
   - Start test với LED detection
   - Đóng form trong khi camera đang detect ROI
   - ✅ Không có exception

## Tài liệu liên quan

- [CAMERA_AUTO_RECONNECT.md](./CAMERA_AUTO_RECONNECT.md) - Camera reconnection handling
- [Mainform.cs](../src/Presentation/Forms/Mainform.cs) - Main form implementation
