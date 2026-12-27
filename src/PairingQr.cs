using System;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Offline QR for short ASCII pairing URLs. Version 3-L has a single block,
// 55 data bytes, 15 Reed-Solomon check bytes and one alignment target.
static class PairingQr
{
    const int Size = 29;
    const int Data = 55;
    static int Multiply(int a, int b)
    {
        int value = 0;
        for (; b != 0; b >>= 1)
        {
            if ((b & 1) != 0) value ^= a;
            a <<= 1;
            if (a >= 256) a ^= 0x11D;
        }
        return value;
    }
    static byte[] Words(string url)
    {
        var bytes = Encoding.ASCII.GetBytes(url);
        if (bytes.Length > 53) throw new ArgumentException("二维码地址过长");
        var data = new byte[Data + 15];
        data[0] = (byte)(0x40 | (bytes.Length >> 4));
        data[1] = (byte)(bytes.Length << 4);
        for (int i = 0; i < bytes.Length; i++)
        {
            data[i + 1] |= (byte)(bytes[i] >> 4);
            data[i + 2] = (byte)(bytes[i] << 4);
        }
        for (int i = bytes.Length + 2; i < Data; i++)
            data[i] = (byte)((i - bytes.Length) % 2 == 0 ? 0xEC : 0x11);
        var generator = new int[16];
        generator[0] = 1;
        for (int degree = 1, root = 1; degree <= 15; degree++, root = Multiply(root, 2))
            for (int j = degree; j > 0; j--)
                generator[j] ^= Multiply(generator[j - 1], root);
        for (int i = 0; i < Data; i++)
        {
            int factor = data[i] ^ data[Data];
            for (int j = 0; j < 15; j++)
                data[Data + j] = (byte)((j == 14 ? 0 : data[Data + j + 1]) ^ Multiply(generator[j + 1], factor));
        }
        return data;
    }

    public static BitmapSource Draw(string url)
    {
        byte[] words = Words(url);
        bool?[,] grid = new bool?[Size, Size];
        void Target(int cx, int cy, int radius)
        {
            for (int x = -radius; x <= radius; x++)
                for (int y = -radius; y <= radius; y++)
                {
                    if (cx + x < 0 || cy + y < 0 || cx + x >= Size || cy + y >= Size) continue;
                    int d = Math.Max(Math.Abs(x), Math.Abs(y));
                    grid[cx + x, cy + y] = radius == 4 ? d != 2 && d != 4 : d != 1;
                }
        }
        for (int i = 0; i < Size; i++) grid[6, i] = grid[i, 6] = i % 2 == 0;
        Target(3, 3, 4);
        Target(Size - 4, 3, 4);
        Target(3, Size - 4, 4);
        Target(22, 22, 2);
        // Format bits for level L, mask zero.
        for (int i = 0; i < 15; i++)
        {
            bool dark = (0x77C4 & (1 << i)) != 0;
            if (i < 8) grid[8, i < 6 ? i : i + 1] = grid[Size - 1 - i, 8] = dark;
            else grid[i == 8 ? 7 : 14 - i, 8] = grid[8, Size - 15 + i] = dark;
        }
        grid[8, Size - 8] = true;
        int bit = 0;
        bool up = true;
        for (int right = Size - 1; right > 0; right -= 2, up = !up)
        {
            if (right == 6) right--;
            for (int i = 0; i < Size; i++)
            {
                int y = up ? Size - 1 - i : i;
                for (int x = right; x >= right - 1; x--)
                {
                    if (grid[x, y].HasValue) continue;
                    bool dark = bit < words.Length * 8 && (words[bit / 8] & (128 >> (bit % 8))) != 0;
                    grid[x, y] = dark ^ ((x + y) % 2 == 0);
                    bit++;
                }
            }
        }
        const int width = Size + 8;
        var pixels = new byte[width * width];
        for (int y = 0; y < width; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = x >= 4 && y >= 4 && x < Size + 4 && y < Size + 4 &&
                    grid[x - 4, y - 4] == true ? (byte)0 : (byte)255;
        var image = BitmapSource.Create(width, width, 96, 96, PixelFormats.Gray8, null, pixels, width);
        image.Freeze();
        return image;
    }
}
