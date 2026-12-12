using UnityEngine;

namespace EchoDemo
{
    /// <summary>Persistent village meadow and rare sighting quests offered by Mia.</summary>
    public static class EchoQuest
    {
        const string AcceptedFlag = "quest_meadow_accepted";
        const string DoneFlag = "quest_meadow_done";
        const string ProgressCount = "quest_meadow_wild";
        const int Goal = 2;
        const string RareAcceptedFlag = "quest_rare_accepted";
        const string RareDoneFlag = "quest_rare_done";
        const string RareRewardClaimedFlag = "quest_rare_reward_claimed";
        const string RareProgressCount = "quest_rare_mossbeast";

        static GameState State => EchoStory.State;

        /// <summary>Dialogue shown when speaking to Mia.</summary>
        public static string Offer()
        {
            if (State == null) return "任务暂时无法开始。";
            if (!State.Has(DoneFlag))
            {
                if (State.Has(AcceptedFlag)) return Status;
                return "草甸最近有野生生物出没。请调查并击败或捕获两只，再回来告诉我。";
            }
            if (!State.Has(RareDoneFlag))
            {
                if (State.Has(RareAcceptedFlag)) return Status;
                return "稀有目击：听说鸣苔林地出现了林地精英。请击败它，再回来告诉我。";
            }
            return "谢谢你，草甸和林地都安全了。";
        }

        /// <summary>Accept the follow-up rare quest once the meadow quest is done.</summary>
        public static void AcceptRare()
        {
            if (State == null) return;
            if (!State.Has(DoneFlag) || State.Has(RareDoneFlag)) return;
            State.Fire(RareAcceptedFlag);
        }

        public static void Accept()
        {
            if (State == null) return;
            if (!State.Has(DoneFlag)) State.Fire(AcceptedFlag);
            else if (!State.Has(RareDoneFlag)) State.Fire(RareAcceptedFlag);
        }

        /// <summary>Call once for a defeated wild creature; valid kills also yield one leaf.</summary>
        public static void Progress(string species, string encounterId = null)
        {
            if (State == null || !IsQuestSpecies(species)) return;
            Items.Add("leaf", 1);
            bool changed = false;
            if (State.Has(AcceptedFlag) && !State.Has(DoneFlag))
            {
                State.Counts[ProgressCount] = Mathf.Min(Goal, State.Count(ProgressCount) + 1);
                changed = true;
            }
            // Only the stable encounter identity can satisfy the rare forest quest.
            if (encounterId == "elite_forest_01" && State.Has(DoneFlag) && State.Has(RareAcceptedFlag) && !State.Has(RareDoneFlag))
            {
                State.Counts[RareProgressCount] = 1;
                // RareDoneFlag is only set on turn-in (CompleteRare); the kill just makes the quest ready.
                changed = true;
            }
            if (changed) EchoShop.Persist();
        }

        static bool IsQuestSpecies(string species) =>
            species == "雾影_小" || species == "雾影" || species == "雾影_厚" || species == "苔兽"
            || species == "浅层雾影" || species == "苔绒团" || species == "晶鸣鸟" || species == "星痕狐" || species == "岩壳龟" || species == "孢子花兽";

        public static bool Ready => State != null && State.Has(AcceptedFlag) &&
            !State.Has(DoneFlag) && State.Count(ProgressCount) >= Goal;
        public static bool RareReady => State != null && State.Has(DoneFlag) && State.Has(RareAcceptedFlag) &&
            !State.Has(RareDoneFlag) && State.Count(RareProgressCount) >= 1;

        /// <summary>Turn in the meadow quest once and receive its rewards.</summary>
        public static void Complete()
        {
            if (!Ready) return;
            Items.Add("trap", 3);
            Items.Add("potion", 2);
            State.Fire(DoneFlag);
        }

        /// <summary>Turn in 稀有目击 once and receive two traps and one potion.</summary>
        public static void CompleteRare()
        {
            if (!RareReady) return;
            if (!State.Has(RareRewardClaimedFlag))
            {
                Items.Add("trap", 2);
                Items.Add("potion", 1);
                State.Fire(RareRewardClaimedFlag);
            }
            State.Fire(RareDoneFlag);
        }

        public static string Status
        {
            get
            {
                if (State == null) return "任务暂不可用";
                if (!State.Has(DoneFlag))
                {
                    if (!State.Has(AcceptedFlag)) return "尚未接受草甸调查";
                    return $"调查草甸：击败或捕获野生生物 {State.Count(ProgressCount)}/{Goal}";
                }
                if (State.Has(RareDoneFlag)) return "稀有目击已完成";
                if (!State.Has(RareAcceptedFlag)) return "尚未接受稀有目击";
                return $"稀有目击：击败林地精英 {Mathf.Min(1, State.Count(RareProgressCount))}/1";
            }
        }
    }
}
