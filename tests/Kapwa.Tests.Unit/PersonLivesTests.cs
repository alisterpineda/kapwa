using Kapwa.Core.Issues;
using Kapwa.Core.Lives;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Xunit;

namespace Kapwa.Tests.Unit;

public class PersonLivesTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    // People by a short name, their facts as "type date", and parent-child ties as "parent>child".
    private sealed class Tree
    {
        private readonly Dictionary<string, Guid> _ids = [];
        private readonly Dictionary<Guid, string> _sexes = [];
        private readonly List<(Guid Person, LifeFact Fact)> _facts = [];
        private readonly List<ParentTie> _ties = [];

        public Tree Person(string name, string sex, params string[] facts)
        {
            _ids[name] = Guid.NewGuid();
            _sexes[_ids[name]] = sex;
            foreach (string fact in facts)
            {
                string[] words = fact.Split(' ', 2);
                _facts.Add((_ids[name], LifeFact.Of(words[0], words.Length > 1 ? words[1] : null)));
            }

            return this;
        }

        public Tree Parent(string parent, params string[] children)
        {
            _ties.AddRange(children.Select(c => new ParentTie(Guid.NewGuid(), _ids[parent], _ids[c])));
            return this;
        }

        public PersonLife Life(string name) =>
            PersonLives.Derive(_sexes, _facts.ToLookup(f => f.Person, f => f.Fact), _ties).Single(l => l.PersonId == _ids[name]);

        public LifeStatusView Status(string name) => LifeStatus.Of(Life(name), Today);
    }

    [Theory]
    [InlineData("death", "deceased", "death", null)]
    [InlineData("burial", "deceased", "burial", null)]
    [InlineData("birth 1905", "deceased", "birth", 1905)]
    [InlineData("birth 1950", "living", "birth", 1950)]
    [InlineData("birth about 1905", "deceased", "birth", 1905)]
    // Ten years either side of 1915 reaches 1925, and a year alone reaches its last day.
    [InlineData("birth about 1915", "living", "birth", 1915)]
    [InlineData("birth 1916", "living", "birth", 1916)]
    [InlineData("birth 24 Dec 1916", "living", "birth", 1916)]
    [InlineData("birth 23 Dec 1916", "deceased", "birth", 1916)]
    [InlineData("birth after 1850", "unknown", "no_dates", null)]
    [InlineData("residence", "unknown", "no_dates", null)]
    // A fact says the person was born by its day, and a marriage that they were 12.
    [InlineData("residence 1910", "deceased", "own_fact", 1910)]
    [InlineData("residence 1920", "unknown", "no_dates", null)]
    [InlineData("marriage 1920", "deceased", "own_fact", 1920)]
    [InlineData("marriage 1930", "unknown", "no_dates", null)]
    [InlineData("engagement 1920", "unknown", "no_dates", null)]
    public void One_fact_gives_a_status(string fact, string status, string reason, int? year) =>
        Assert.Equal(new LifeStatusView(status, reason, year), new Tree().Person("a", "male", fact).Status("a"));

    [Fact]
    public void A_person_with_no_facts_is_of_unknown_status() =>
        Assert.Equal(new LifeStatusView("unknown", "no_dates", null), new Tree().Person("a", "male").Status("a"));

    [Fact]
    public void A_childs_birth_reaches_each_generation_above()
    {
        Tree tree = new Tree().Person("grandmother", "female").Person("father", "male").Person("child", "male", "birth 1935")
            .Parent("grandmother", "father").Parent("father", "child");
        Assert.Equal(new DateOnly(1923, 12, 31), tree.Life("father").BornBy);
        Assert.Equal("unknown", tree.Status("father").Status);
        Assert.Equal(new LifeStatusView("deceased", "child", 1923), tree.Status("grandmother"));
        Assert.Equal("living", tree.Status("child").Status);
    }

    [Fact]
    public void A_parents_death_bounds_a_child_and_a_father_may_die_before_the_birth()
    {
        Tree tree = new Tree().Person("mother", "female", "death 1916-06-01").Person("father", "male", "death 1916-06-01")
            .Person("hers", "male").Person("his", "male").Parent("mother", "hers").Parent("father", "his");
        Assert.Equal(new LifeStatusView("deceased", "parent_death", 1916), tree.Status("hers"));
        Assert.Equal(new DateOnly(1917, 6, 1), tree.Life("his").BornBy);
        Assert.Equal("unknown", tree.Status("his").Status);
    }

    // The labels say "by" that year, so it is the last one the date can mean, ten years after an "about" date.
    [Fact]
    public void A_relatives_year_is_the_last_their_date_can_mean()
    {
        Tree tree = new Tree().Person("parent", "male").Person("child", "male", "birth about 1900", "death about 1890")
            .Person("grandchild", "male").Parent("parent", "child").Parent("child", "grandchild");
        Assert.Equal(new LifeStatusView("deceased", "child", 1910), tree.Status("parent"));
        Assert.Equal(new LifeStatusView("deceased", "parent_death", 1900), tree.Status("grandchild"));
    }

    [Fact]
    public void A_parents_limit_reaches_the_other_children()
    {
        Tree tree = new Tree().Person("mother", "female").Person("dated", "male", "birth 1850").Person("undated", "female")
            .Parent("mother", "dated", "undated");
        Assert.Equal(new LifeStatusView("deceased", "parent", 1838), tree.Status("undated"));
        Assert.Equal(new DateOnly(1898, 12, 31), tree.Life("undated").BornBy);
    }

    [Fact]
    public void An_own_birth_decides_over_everything_else_and_is_what_reaches_the_parents()
    {
        Tree tree = new Tree().Person("parent", "female").Person("child", "male", "birth 1905", "baptism 1990", "residence 1890")
            .Parent("parent", "child");
        Assert.Equal(new LifeStatusView("living", "baptism", 1990), tree.Status("child"));
        Assert.Equal("unknown", tree.Status("parent").Status);
    }

    [Theory]
    [InlineData("residence 1890", "marriage 1968")]
    [InlineData("residence 1890", "residence 1990")]
    [InlineData("residence 1890", "residence after 1990")]
    [InlineData("residence 1890", "birth after 1950")]
    public void Facts_too_far_apart_conflict_and_infer_nothing(string early, string late)
    {
        Tree tree = new Tree().Person("parent", "male").Person("a", "male", early, late).Parent("parent", "a");
        Assert.Equal(new LifeStatusView("unknown", "conflict", null), tree.Status("a"));
        Assert.Null(tree.Life("parent").BornBy);
    }

    [Fact]
    public void A_child_born_long_after_the_limit_conflicts_with_it() =>
        Assert.Equal(
            new LifeStatusView("unknown", "conflict", null),
            new Tree().Person("a", "male", "residence 1890").Person("child", "male", "birth 1990").Parent("a", "child").Status("a"));

    // Born by 1890 of the mother, which the marriage in 1955 is too long after, though it is not after the residence in 1900.
    [Fact]
    public void A_conflict_that_only_a_parent_brings_out_leaves_the_other_parent_nothing()
    {
        Tree tree = new Tree().Person("mother", "female", "birth 1830").Person("father", "male")
            .Person("a", "male", "residence 1900", "marriage 1955").Parent("mother", "a").Parent("father", "a");
        Assert.Equal(new LifeStatusView("unknown", "conflict", null), tree.Status("a"));
        Assert.Null(tree.Life("father").BornBy);
    }

    [Fact]
    public void Parents_in_a_loop_get_no_limit()
    {
        Tree tree = new Tree().Person("a", "male").Person("b", "male").Person("child", "male", "birth 1890")
            .Parent("a", "b").Parent("b", "a", "child");
        Assert.Null(tree.Life("a").BornBy);
        Assert.Null(tree.Life("b").BornBy);
    }

    // The top of a long line is also recorded as the parent of the bottom one, so a limit could go round forever, each time earlier.
    [Fact]
    public void A_limit_does_not_come_back_to_where_it_began()
    {
        Tree tree = new();
        string[] line = [.. Enumerable.Range(0, 12).Select(i => $"p{i}")];
        foreach (string name in line)
        {
            tree.Person(name, "female");
        }

        tree.Person("last", "male", "birth 1990").Parent(line[^1], "last").Parent(line[0], line[^1]);
        for (int i = 0; i < line.Length - 1; i++)
        {
            tree.Parent(line[i], line[i + 1]);
        }

        // Born by 1906 of the top one, and a mother in 1990, so nothing goes up the line from her.
        Assert.Equal(new LifeStatusView("unknown", "conflict", null), tree.Status(line[^1]));
        Assert.Null(tree.Life(line[0]).BornBy);
    }
}