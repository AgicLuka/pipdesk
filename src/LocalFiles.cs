using System;
using System.IO;
using System.Text;
using System.Security;

namespace PipDesk
{
    internal static class LocalFiles
    {
        // Check the drive and every existing ancestor before consulting a provider,
        // sidecar or database. Never probe UNC paths or follow junctions.
        public static bool Allowed(string path)
        {
            if(string.IsNullOrEmpty(path) || path.Length<3 ||
                !((path[0]>='A' && path[0]<='Z') || (path[0]>='a' && path[0]<='z')) ||
                path[1]!=':' || (path[2]!='\\' && path[2]!='/') || path.IndexOf(':',2)>=0)return false;
            try{
                var full=Path.GetFullPath(path);
                string current=Path.GetPathRoot(full);
                var type=new DriveInfo(current).DriveType;
                if(type!=DriveType.Fixed && type!=DriveType.Removable)return false;
                foreach(var part in full.Substring(current.Length).Split('\\')){
                    if(part.Length==0)continue;
                    current=Path.Combine(current,part);
                    try{
                        if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)return false;
                    }catch(FileNotFoundException){return true;}
                     catch(DirectoryNotFoundException){return true;}
                }
                return true;
            }catch(IOException){return false;}
             catch(ArgumentException){return false;}
             catch(NotSupportedException){return false;}
             catch(UnauthorizedAccessException){return false;}
             catch(SecurityException){return false;}
        }

        public static void Require(string path)
        {
            if(!Allowed(path))throw new UnauthorizedAccessException("A local, non-linked path is required.");
        }

        // Snapshot the initial byte count. A writer appending forever cannot grow the buffer.
        public static byte[] Read(string path,int limit,bool tail=false)
        {
            Require(path);
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long length=file.Length;
                if(!tail && length>limit)throw new InvalidDataException("File exceeds the size limit.");
                int count=(int)Math.Min(length,limit);
                if(length>count)file.Position=length-count;
                var data=new byte[count];
                int offset=0;
                while(offset<count){
                    int n=file.Read(data,offset,count-offset);
                    if(n==0)throw new EndOfStreamException();
                    offset+=n;
                }
                return data;
            }
        }
        public static string Text(string path,int limit)
        {
            return new UTF8Encoding(false,true).GetString(Read(path,limit)).TrimStart('\uFEFF');
        }
    }
}
