using System;
using System.IO;
using System.Text;

namespace ZBPlugins.Edz {
    // XmlReader otherwise materializes each embedded CAD shape as one huge
    // UTF-16 attribute. The review only consumes variant headers. Compress the
    // interior of long ASCII digit/semicolon runs in this specific attribute
    // for that reader only. Never elide markup, entities, quotes, invalid
    // characters or the original bytes used by rendering, hashing or output.
    internal sealed class MacroStream:Stream {
        static readonly byte[] Marker=Encoding.ASCII.GetBytes(" A2983=\"");
        readonly Stream source;
        readonly byte[] block=new byte[65536];
        int position,available,matched;
        internal MacroStream(Stream stream){source=stream;}
        int Refill(){
            int n;
            while((n=source.Read(block,0,block.Length))>0){
                EdzArchive.CheckStop();
                int write=0;
                for(int i=0;i<n;) {
                    if(matched==Marker.Length) {
                        int start=i;
                        while(i<n && ((uint)(block[i]-48)<=9 || block[i]==59))i++;
                        // Keep the beginning of each run including all short values.
                        int keep=Math.Min(128,i-start);
                        if(keep>0 && write!=start)Buffer.BlockCopy(block,start,block,write,keep);
                        write+=keep;
                        if(i==n)break;
                        matched=0;
                    }
                    byte b=block[i++];
                    matched=b==Marker[matched]?matched+1:b==Marker[0]?1:0;
                    block[write++]=b;
                }
                if(write!=0)return write;
            }
            return 0;
        }
        public override int Read(byte[] buffer,int offset,int count){
            if(count==0)return 0;
            if(position==available){position=0;available=Refill();}
            int n=Math.Min(count,available-position);
            if(n>0)Buffer.BlockCopy(block,position,buffer,offset,n);
            position+=n;return n;
        }
        public override bool CanRead {get{return true;}}
        public override bool CanWrite {get{return false;}}
        public override bool CanSeek {get{return false;}}
        public override void Flush(){}
        public override long Length {get{throw new NotSupportedException();}}
        public override long Position {get{throw new NotSupportedException();} set{throw new NotSupportedException();}}
        public override long Seek(long offset,SeekOrigin origin){throw new NotSupportedException();}
        public override void SetLength(long value){throw new NotSupportedException();}
        public override void Write(byte[] buffer,int offset,int count){throw new NotSupportedException();}
    }
}
