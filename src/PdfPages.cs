using System;
using System.IO;
using System.Collections.Generic;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Data.Pdf;
using System.Windows.Media.Imaging;

// Use the system PDF renderer, keeping the source document read-only.
static class PdfPages
{
    static void Wait(Windows.Foundation.IAsyncInfo operation)
    {
        // Called only on the loader thread, never on the WPF dispatcher.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (operation.Status == Windows.Foundation.AsyncStatus.Started)
        {
            if (clock.Elapsed.TotalSeconds > 25)
            {
                operation.Cancel();
                throw new IOException("PDF 加载超时");
            }
            System.Threading.Thread.Sleep(6);
        }
        if (operation.Status != Windows.Foundation.AsyncStatus.Completed)
            throw new IOException("PDF 读取失败", operation.ErrorCode);
    }
    static T ReadResult<T>(Windows.Foundation.IAsyncOperation<T> operation)
    {
        Wait(operation);
        return operation.GetResults();
    }
    static PdfDocument Document(string path)
    {
        var file = ReadResult(StorageFile.GetFileFromPathAsync(path));
        return ReadResult(PdfDocument.LoadFromFileAsync(file));
    }
    public static IEnumerable<PageRef> Read(string path)
    {
        var pdf = Document(path);
        for (int i = 0; i < pdf.PageCount; i++)
            yield return new PageRef { PathName = path, PdfIndex = i };
    }
    public static BitmapSource Load(string path, int index, int thumb)
    {
        var pdf = Document(path);
        using (var page = pdf.GetPage((uint)index))
        using (var data = new InMemoryRandomAccessStream())
        {
            var options = new PdfPageRenderOptions { DestinationWidth = (uint)(thumb > 0 ? thumb : 1700) };
            var op = page.RenderToStreamAsync(data, options);
            Wait(op);
            op.GetResults();
            data.Seek(0);
            using (var reader = new DataReader(data))
            {
                if (data.Size > 134217728)
                    throw new InvalidDataException();
                var read = reader.LoadAsync((uint)data.Size);
                Wait(read);
                byte[] bytes = new byte[read.GetResults()];
                reader.ReadBytes(bytes);
                // Windows can scale the rendered PDF with the display DPI. Keep previews at the requested pixel width.
                using (var memory = new MemoryStream(bytes))
                    return PageRef.Decode(memory, thumb);
            }
        }
    }
}
