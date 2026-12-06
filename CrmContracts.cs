using System.Linq;
using System.Threading;

namespace WSNexus;

internal interface ICustomerDirectoryReader
{
    int[] DirectoryCounts();
    CrmStore.DirectoryPage ReadDirectory(Section section,string query,int investor,int sort,int index,int limit,CancellationToken token=default,int[]? selected=null,DirectoryFilters? attribution=null,DirectoryScope? scope=null,string? ledgerState=null,string[]? selectedReferences=null,int? customerId=null);
}

internal sealed record ReceivingAccount(string Name,string Kind,string Folder);

internal interface IAccountDirectory
{
    ReceivingAccount[] ReceivingAccounts();
    string[][] ManagedAccounts(string? kind,string? state,string name);
}

internal interface ILocalAutomation
{
    int RunAutomaticRules(long? onlyRule=null);
}

internal interface ILocalIntake
{
    int RecoverGroupEvents(int limit=100);
    int RunDemoAvatarJobs();
    string ProcessFeed(string account,string kind,string folder,string file);
    FeedAlert? RecordFeedFailure(string account,string reason,string? file,string? folder);
    (string Summary,FeedAlert Alert)[] TakeMemberAlerts(bool departuresOnly=false);
}

internal sealed partial class CrmStore : ICustomerDirectoryReader,IAccountDirectory,ILocalIntake,ILocalAutomation
{
    public ReceivingAccount[] ReceivingAccounts()=>Query("""
        SELECT name,kind,folder FROM account JOIN feed_state ON account=name
        WHERE folder<>'' AND state='接收中'
        """).Select(row=>new ReceivingAccount(row[0],row[1],row[2])).ToArray();
}
