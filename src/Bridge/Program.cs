namespace Leopard;
internal class Program
{
    static void Main(string[] args)
    {
        if(args is ["--connect",var pipe,var owner] && int.TryParse(owner,out var id))
            try {Channel.Serve(pipe,id);} catch {}
    }
}
