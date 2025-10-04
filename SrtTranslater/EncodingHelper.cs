using System.Text;

namespace SrtTranslater;

public static class EncodingHelper
{
    public static Encoding DetectEncoding(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        if (data.Length >= 2)
        {
            if (data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode; // UTF-16 LE
            if (data[0] == 0xFE && data[1] == 0xFF) return Encoding.BigEndianUnicode; // UTF-16 BE
        }
        if (data.Length >= 4)
        {
            if (data[0] == 0xFF && data[1] == 0xFE && data[2] == 0x00 && data[3] == 0x00) return Encoding.UTF32; // LE
            if (data[0] == 0x00 && data[1] == 0x00 && data[2] == 0xFE && data[3] == 0xFF) return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        }

        // Try UTF-8
        var utf8 = new UTF8Encoding(false, true);
        try
        {
            utf8.GetString(data); // will throw on invalid
            return new UTF8Encoding(false);
        }
        catch { }

        // Register code pages for GBK/GB18030 detection
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Try GB18030 then GBK
        try
        {
            var gb18030 = Encoding.GetEncoding(54936); // GB18030
            gb18030.GetString(data);
            return gb18030;
        }
        catch { }
        try
        {
            var gbk = Encoding.GetEncoding(936);
            gbk.GetString(data);
            return gbk;
        }
        catch { }

        return new UTF8Encoding(false); // fallback
    }
}
