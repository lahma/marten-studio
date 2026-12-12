using System.Text;

using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Services;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// Every sentence <c>KafkaTailText</c> says to a visitor, in a baseline of its own beside the Kafka module's (D49): the label of the plan's notes, the line of a paused
/// tail for every pause, the line of one that is over for every stop reason, the live line, the chips, the refusals and the notes about what the tail did not cover,
/// so that a change of wording on the live tail page is read as a diff. <see cref="WordsSnapshot" /> cannot write the class (a method returns the pause or nothing),
/// so each sentence is written here under the name of the call that makes it. The caveats of a session are said by <c>KafkaTailPageTests</c>.
/// </summary>
public class KafkaTailWordsTests
{
    [Fact]
    public Task The_live_tails_words_are_pinned() =>
        Verify(Text(), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioKafkaTail");

    private static string Text()
    {
        KafkaScanLimits limits = new();
        StringBuilder text = new();

        void Add(string name, string sentence) => text.Append("[" + name + "]\n" + sentence + "\n\n");

        Add("PlanNotesHeading", KafkaTailText.PlanNotesHeading);
        Add("StartedLine", KafkaTailText.StartedLine);
        Add("PendingChange", KafkaTailText.PendingChange);
        Add("SyntaxLead", KafkaTailText.SyntaxLead);
        Add("CaveatsTitle", KafkaTailText.CaveatsTitle);

        foreach (KafkaTailPause pause in Enum.GetValues<KafkaTailPause>())
        {
            Add("PausedLine(" + pause + ")", KafkaTailText.PausedLine(pause, limits, null, 5));
        }

        foreach (KafkaScanStopReason reason in Enum.GetValues<KafkaScanStopReason>())
        {
            Add("Ended(" + reason + ")", KafkaTailText.Ended(reason));
        }

        foreach (KafkaScanRefusal refusal in Enum.GetValues<KafkaScanRefusal>())
        {
            Add("Refusal(" + refusal + ")", KafkaTailText.Refusal(refusal, null));
        }

        Add("Running(from the end)", KafkaTailText.Running(["orders", "payments"], true, 1_234, 5_000_000, 7, TimeSpan.FromSeconds(185), TimeSpan.FromMinutes(5)));
        Add("Running(on from where it paused)", KafkaTailText.Running(["orders"], false, 1, 100, 0, TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(5)));
        Add("LiveChip(1)", KafkaTailText.LiveChip(1));
        Add("BehindChip(orders, 2)", KafkaTailText.BehindChip("orders", 2));
        Add("MoreBehind(3)", KafkaTailText.MoreBehind(3));
        Add("Faster(5, 1000)", KafkaTailText.Faster(5, 1_000));
        Add("Jumped(4)", KafkaTailText.Jumped(4));
        Add("GapSentence(orders/3 2-4)", KafkaTailText.GapSentence(new KafkaScanGap("orders", 3, 2, 4, 2)));

        return text.ToString();
    }
}
