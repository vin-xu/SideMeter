using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// The .NET Framework C# compiler emits a new module GUID and MSVC emits link
// timestamps. Compare all other bytes, including code, signatures and resources.
public static class BuildFingerprint {
    public static string Compute(string path) {
        byte[] image=File.ReadAllBytes(path);
        int pe=BitConverter.ToInt32(image,60);
        if(BitConverter.ToUInt32(image,pe)!=0x4550 || BitConverter.ToUInt16(image,pe+4)!=0x8664)
            throw new InvalidDataException("Expected an x64 PE: "+path);
        int options=pe+24;
        if(BitConverter.ToUInt16(image,options)!=0x20b) throw new InvalidDataException("Expected PE32+");
        int directories=options+112;
        int sections=options+BitConverter.ToUInt16(image,pe+20);
        int count=BitConverter.ToUInt16(image,pe+6);
        Func<int,int> offset=rva=>{
            for(int i=0;i<count;i++) {
                int section=sections+40*i;
                int relative=rva-BitConverter.ToInt32(image,section+12);
                if(relative>=0 && relative<BitConverter.ToInt32(image,section+16))
                    return BitConverter.ToInt32(image,section+20)+relative;
            }
            throw new InvalidDataException("Invalid section address");
        };
        Array.Clear(image,pe+8,4);
        int debug=BitConverter.ToInt32(image,directories+6*8);
        if(debug!=0) {
            int size=BitConverter.ToInt32(image,directories+6*8+4);
            if(size%28!=0) throw new InvalidDataException("Invalid debug directory");
            for(int i=0;i<size;i+=28) Array.Clear(image,offset(debug)+i+4,4);
        }
        int cli=BitConverter.ToInt32(image,directories+14*8);
        if(cli!=0) {
            int metadata=offset(BitConverter.ToInt32(image,offset(cli)+8));
            NormalizeModuleId(image,metadata);
        }
        using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(image));
    }

    static void NormalizeModuleId(byte[] image,int metadata) {
        int header=metadata+16+((BitConverter.ToInt32(image,metadata+12)+3)&~3);
        int streams=BitConverter.ToUInt16(image,header+2);
        int entry=header+4;
        int guid=-1,strings=-1,stringsSize=0;
        for(int i=0;i<streams;i++) {
            int start=metadata+BitConverter.ToInt32(image,entry);
            int size=BitConverter.ToInt32(image,entry+4);
            int name=entry+8;
            int length=Array.IndexOf(image,(byte)0,name)-name;
            switch(Encoding.ASCII.GetString(image,name,length)) {
                case "#GUID":
                    if(size!=16) throw new InvalidDataException("Expected one module GUID");
                    guid=start;
                    break;
                case "#Strings": strings=start; stringsSize=size; break;
            }
            entry=name+((length+4)&~3);
        }
        if(guid<0 || strings<0) throw new InvalidDataException("Missing CLR metadata");
        var id=new byte[16];
        Array.Copy(image,guid,id,0,16);
        Array.Clear(image,guid,16);
        const string prefix="<PrivateImplementationDetails>{";
        string tag=prefix+new Guid(id).ToString("D").ToUpperInvariant()+"}\0";
        int index=Encoding.ASCII.GetString(image,strings,stringsSize).IndexOf(tag,StringComparison.Ordinal);
        if(index>=0) Array.Clear(image,strings+index+prefix.Length,36);
    }
}
