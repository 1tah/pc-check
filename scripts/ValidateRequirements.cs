using System;
using System.IO;
using System.Text;
using RemoteWorkCheck;
internal static class ValidateRequirements {
    public static int Main(string[] args) {
        try {Requirements.FromJson(File.ReadAllText(args[0],Encoding.UTF8));Console.WriteLine("Профиль требований корректен.");return 0;}
        catch(Exception ex){Console.Error.WriteLine("Ошибка requirements.json: "+ex.Message);return 1;}
    }
}
