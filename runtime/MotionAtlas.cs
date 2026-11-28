using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace QibaiDesktop
{
    sealed class MotionAtlas
    {
        const string Resource = "Qibai.Art.motion-v1.bin";
        sealed class Entry
        {
            public int Parent, X, Y, Width, Height;
            public long Offset;
        }

        readonly Assembly assembly;
        readonly Dictionary<string,int> names = new Dictionary<string,int>(StringComparer.Ordinal);
        readonly Entry[] entries;
        readonly int width, height;
        byte[] neutral, key, frame, residual;
        int activeKey = -1;

        public MotionAtlas(Assembly assembly)
        {
            this.assembly = assembly;
            using (var stream = assembly.GetManifestResourceStream(Resource))
            {
                if (stream == null) return;
                using (var input = new BinaryReader(stream))
                {
                    if (Encoding.ASCII.GetString(input.ReadBytes(4)) != "QMV1")
                        throw new InvalidDataException("Invalid motion atlas.");
                    width = input.ReadInt32();
                    height = input.ReadInt32();
                    int count = input.ReadInt32();
                    if (width < 1 || width > 4096 || height < 1 || height > 4096 || count < 2 || count > 8192)
                        throw new InvalidDataException("Invalid motion atlas dimensions.");
                    entries = new Entry[count];
                    for (int i=0; i<count; i++)
                    {
                        string name = Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
                        var item = new Entry { Parent=input.ReadInt32(), X=input.ReadUInt16(), Y=input.ReadUInt16(),
                            Width=input.ReadUInt16(), Height=input.ReadUInt16() };
                        int compressedLength = input.ReadInt32();
                        item.Offset = stream.Position;
                        if (item.X+item.Width > width || item.Y+item.Height > height ||
                            compressedLength < 0 || compressedLength > stream.Length-item.Offset ||
                            (compressedLength > 0) != (item.Width*item.Height > 0) ||
                            (i==0 ? item.Parent!=-1 || name.Length!=0 :
                             name.Length==0 || item.Parent<0 || item.Parent>=i ||
                             (item.Parent>0 && entries[item.Parent].Parent!=0)))
                            throw new InvalidDataException("Invalid motion atlas frame.");
                        entries[i] = item;
                        if (i>0) names.Add(name,i);
                        stream.Seek(compressedLength, SeekOrigin.Current);
                    }
                }
            }
        }

        public Bitmap TryGetBitmap(string name)
        {
            int index;
            if (!names.TryGetValue(name, out index)) return null;
            lock (names)
            {
                // Scratch buffers are shared among frames. The returned bitmap owns
                // its own memory, so callers can draw or dispose it independently.
                if (neutral == null)
                {
                    int bytes = width*height*4;
                    residual = new byte[bytes];
                    neutral = new byte[bytes];
                    key = new byte[bytes];
                    frame = new byte[bytes];
                    Apply(entries[0],neutral);
                }
                Entry entry = entries[index];
                int parent = entry.Parent==0 ? index : entry.Parent;
                if (parent != activeKey)
                {
                    Buffer.BlockCopy(neutral,0,key,0,key.Length);
                    Apply(entries[parent],key);
                    activeKey=parent;
                }
                if (parent==index) return BitmapFrom(key);
                Buffer.BlockCopy(key,0,frame,0,frame.Length);
                Apply(entry,frame);
                return BitmapFrom(frame);
            }
        }

        void Apply(Entry entry, byte[] pixels)
        {
            int length = entry.Width*entry.Height*4;
            if (length == 0) return;
            using (var data=assembly.GetManifestResourceStream(Resource))
            {
                data.Position = entry.Offset;
                using (var deflate=new DeflateStream(data,CompressionMode.Decompress))
                {
                    for (int read=0; read<length;)
                    {
                        int bytes = deflate.Read(residual,read,length-read);
                        if (bytes==0) throw new EndOfStreamException();
                        read+=bytes;
                    }
                }
            }
            int p=0;
            for (int y=0; y<entry.Height; y++)
            {
                int dest=4*((entry.Y+y)*width+entry.X);
                int end=dest+entry.Width*4;
                for (; dest<end; dest+=4,p+=4)
                {
                    int green=residual[p+1];
                    pixels[dest]=(byte)(pixels[dest]+residual[p]+green);
                    pixels[dest+1]=(byte)(pixels[dest+1]+green);
                    pixels[dest+2]=(byte)(pixels[dest+2]+residual[p+2]+green);
                    pixels[dest+3]=(byte)(pixels[dest+3]+residual[p+3]);
                }
            }
        }

        Bitmap BitmapFrom(byte[] pixels)
        {
            var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb);
            var bounds=new Rectangle(0,0,width,height);
            var data=bitmap.LockBits(bounds,ImageLockMode.WriteOnly,bitmap.PixelFormat);
            try
            {
                if (data.Stride==width*4) Marshal.Copy(pixels,0,data.Scan0,pixels.Length);
                else for (int y=0;y<height;y++)
                    Marshal.Copy(pixels,y*width*4,IntPtr.Add(data.Scan0,y*data.Stride),width*4);
            }
            finally { bitmap.UnlockBits(data); }
            return bitmap;
        }
    }
}
