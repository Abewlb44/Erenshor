namespace AscendantRealms
{
    // What is told in each chapter of the story, one for every Heroic Tier. Every tier is a world that Edrath, the Lampless
    // King, has emptied of its light and given to a servant: the host of the tier.
    internal static class StoryText
    {
        internal sealed class Chapter
        {
            internal readonly string Title, Opening, Envoy, EnvoyScene, EnvoyGreets, EnvoyFalls, LordGreets, LordFalls, Closing;
            internal readonly (string Scene, string Text)[] Pages;
            internal string KingGreets, KingLeaves, KingGloats;
            internal Chapter(string title, string opening, (string, string)[] pages, string envoyScene, string envoy, string envoyGreets, string envoyFalls, string lordGreets, string lordFalls, string closing)
            {
                Title = title; Opening = opening; Pages = pages; EnvoyScene = envoyScene; Envoy = envoy; EnvoyGreets = envoyGreets; EnvoyFalls = envoyFalls;
                LordGreets = lordGreets; LordFalls = lordFalls; Closing = closing;
            }
        }

        internal const string King = "Edrath, the Lampless King", Crownless = "Edrath, the Crownless", Short = "Edrath";

        internal static readonly Chapter[] Chapters =
        {
            new Chapter("The Coin with No Face",
                "This is Erenshor, and it is not. The roads are the same, but raiders hold them, and every one of them is paid in the same blank coin. Somebody bought this world. Find out who.",
                new[]
                {
                    ("Tutorial", "\"Count the lamps in every harbour before you burn it. He pays by the lamp.\""),
                    ("Bonepits", "\"Garrok asked what the King wants with lamplight. The King said: it is not for me. Garrok did not ask again.\""),
                    ("Krakengard", "\"The next wages are at the hollow under the mountain. Ask for the Paymaster. Bring no fire.\"")
                },
                "Underspine", "Dane Ashlock, the Paymaster", "You are not on my list. Everyone who lives is on my list.", "Keep the coin. Look at it in the dark, and you will see his face.",
                "So you killed my paymaster. Good. I never liked being owned.", "He has other worlds, you know. I only ever had the one.",
                "The coin shows a crowned head with no eyes: Edrath, the Lampless King. This world was the first he sold. There are more behind it."),
            new Chapter("What the Pack Remembers",
                "In the second world nobody is left to pay. Beasts hunt in squads, as soldiers do, and they only hunt people who carry a light.",
                new[]
                {
                    ("Underspine", "A collar of black iron. Inside is written: \"She was a queen of wolves. Now she is a door, and I hold the key.\""),
                    ("Undercity", "\"We put out the candles and the howling stopped. We lit one for the baby. Only one.\""),
                    ("Elderstone", "\"The old wolf wears the first collar. It sleeps where the flowers grow on graves.\"")
                },
                "BloomingSepulcher", "Old Greymaw, the Collared", "The old wolf does not growl. It looks at your torch, and it is sorry.", "The collar breaks. For a breath, the whole pack is silent.",
                "First I hunted for hunger. Then I hunted for him. Show me which is stronger.", "The collar is off. Run, all of you. Run where he has no name.",
                "Edrath does not kill a world. He puts its light out and leaves somebody to keep it dark. But where does he take the light?"),
            new Chapter("The King at the Door",
                "Here even the stone has woken, and it is angry. Something heavy was dragged through these halls, through rock, as if walls were curtains.",
                new[]
                {
                    ("Krakengard", "\"He walked in through the wall, polite as a guest, and asked us where we kept the sun.\""),
                    ("Elderstone", "\"The miners dug out a lamp as big as a house, still warm. In the morning the lamp was gone, and so was the morning.\""),
                    ("Rockshade", "\"Stone remembers everyone who stood on it. It says he stood here once before, as a young man, and that he wept.\"")
                },
                "Glowmere", "Cinderhusk, the Lamp-Eater", "Warm. You are warm. Give.", "It cracks open, and a hundred small stolen lights fly out.",
                "I HELD UP THIS WORLD. HE ASKED ME TO PUT IT DOWN.", "NOW IT IS LIGHT AGAIN. NOW IT IS LIGHT.",
                "You have seen him, and he has seen you. He carried a lamp with no flame, and he held it like a sleeping child.")
            {
                KingGreets = "So you are the one who keeps lighting candles behind me. Come here. Let me see whether you are worth a whole night.",
                KingLeaves = "You burn well. No, not today. I have a world to fetch before morning.",
                KingGloats = "A short candle. I will let you grow a little taller."
            },
            new Chapter("Every Egg a Lantern",
                "The nests glow. The brood is raised on lamplight, and it has learned to like it. Something here is breeding light like cattle.",
                new[]
                {
                    ("Underspine", "\"One lantern to each egg. Do not count aloud: the big one can count too.\""),
                    ("Undercity", "\"The King sends the full lanterns home. We asked which home. He said: the only one.\""),
                    ("Glowmere", "\"The matron carries the best of them down to the lake herself, where it is deep enough that nothing shines through.\"")
                },
                "Abyssal", "Ixil, Matron of Lanterns", "Hush. They are almost ripe.", "The lanterns go out one by one, and under the lake something sighs.",
                "My children have a king for an uncle. Do you think that he will come, when I call?", "He did not come. He did not even look.",
                "All the light goes to one place: a city called Aldermere, in the first world of all. Edrath was its lamplighter before he was its king."),
            new Chapter("The Gospel of the Dark",
                "Here they pray to him. Nobody had to be forced. He told them what is coming, and they believed him, and they were right to.",
                new[]
                {
                    ("Bonepits", "\"There is a Night older than the stars. It eats one world, and then the next. It cannot be fought. It can be fed.\""),
                    ("ShiveringTomb", "\"Blessed is the King, who feeds it other worlds, so that Aldermere may see one more evening.\""),
                    ("Jaws", "\"The King's Hand reads the last verse in the fallen city. Only those who put out their own eyes may hear it.\"")
                },
                "Braxonia", "Sister Quill, the King's Hand", "You still think that he is the villain. Sit down. This will take a moment.", "Ask him when he last saw a lamp burn in Aldermere. Ask him. I never dared to.",
                "My faith is a simple one. Somebody must go into the dark, and I would rather it were you.", "I see no Night. I see nothing. Is that not the same?",
                "He is not a conqueror. He is a frightened man who pays a debt with other people's homes.")
            {
                KingGreets = "You read my book. Then you know. Nine hundred thousand people sleep in Aldermere tonight, because this world does not. Which of them would you wake?",
                KingLeaves = "You think that I enjoy it. I stopped enjoying things six worlds ago.",
                KingGloats = "Lie still. It is quicker than what I keep away from you."
            },
            new Chapter("Two Shadows, One Lamp",
                "Everybody here has two shadows. One is their own. The other leans towards the door, as though it had heard its name.",
                new[]
                {
                    ("Tutorial", "\"My second shadow lit a lamp last night. In its light I saw a city. All the windows were dark.\""),
                    ("ShiveringTomb", "\"We asked the shade where it came from. It said: Aldermere. We asked how long ago. It laughed until it came apart.\""),
                    ("VitheosEnd", "\"The unlit twin digs in the bone pits. It looks for its own grave, and it is afraid of finding it.\"")
                },
                "Bonepits", "Halden, the Unlit Twin", "I was a baker in Aldermere. I think I was. Do you smell bread?", "Oh. There it is. The date on the stone is so old.",
                "We were two, and he made us one. You are one. Shall he make you none?", "We remember the door now. Nobody came out of it. Nobody was left.",
                "The shades are the people of Aldermere. They have been dead for a very long time, and nobody has told the King."),
            new Chapter("A War for Nobody",
                "The camps drum all night. Ask any of them what they are fighting for, and they will give you the name of a city that none of them has seen.",
                new[]
                {
                    ("Krakengard", "\"Orders: take the hill. Orders: hold the hill. Orders: nobody has sent orders since the spring.\""),
                    ("Rockshade", "\"I marched the King's light home myself. There was a gate and a street. I set the lamp down, and the dark licked it up like milk.\""),
                    ("PrielPlateau", "\"I told the drum lord what I saw at the gate. He says I must never say it where the King can hear. He keeps me close, at the Jaws.\"")
                },
                "Jaws", "Hoggar, Keeper of the Secret", "You read the letter. Then you know why I cannot let you leave.", "Do not tell him. He is the worst man I ever met, and still, do not tell him.",
                "A soldier does not ask. I did ask. That is why I am here, and not at home.", "Somebody tell the camps. It is over. It has been over.",
                "Aldermere is gone. It was gone before the second world fell. Every light that he stole went straight into the Night.")
            {
                KingGreets = "My own general says I should not speak to you. He would not say why. You tell me, then. What does he know?",
                KingLeaves = "Liar. LIAR. There are lamps in every window. I lit them myself!",
                KingGloats = "You see? The dead tell no lies. I prefer you this way."
            },
            new Chapter("The House He Dreams Of",
                "This world is a dream, and it is his. The halls turn back on themselves, and all of them lead to the same street, with a lamp in every window.",
                new[]
                {
                    ("BloomingSepulcher", "\"The maze queen builds him Aldermere each night, from whatever she can find. Last night she was short of children's voices.\""),
                    ("Glowmere", "\"He walks down the street and touches every door. He never opens one. He tells us that it is late, and they are sleeping.\""),
                    ("Abyssal", "\"She sings the street together at the falls. If the song stops, he will wake up. Please, do not let him wake up.\"")
                },
                "PrielPlateau", "Tansy, Who Sings the Street", "Softly, softly. He has only just fallen asleep.", "The song stops. Somewhere, a man starts to shout.",
                "I gave him the only mercy he ever had. And you have come to take it away.", "Then let him wake. Let him look. And let us hope that there is anything left of him.",
                "The dream is broken. He has opened one of the doors. Now he knows."),
            new Chapter("The Oath of Empty Helmets",
                "An army of bones stands in rows and waits. They were the lamplighters' guard of Aldermere, and they still have their orders: let nobody tell the King.",
                new[]
                {
                    ("Bonepits", "\"We died at the gate, all of us, in the first hour. We thought that he knew. He thanked us for holding it.\""),
                    ("VitheosEnd", "\"The Night did not break its bargain. It had never made one. He was talking to the dark, and he took the silence for a yes.\""),
                    ("Braxonia", "\"The standard of Aldermere still flies over the old kraken hold. Voss carries it. He has no arms. He carries it.\"")
                },
                "Krakengard", "Voss, Bearer of the Standard", "Halt. The King is not to be disturbed. That is all I have left. Please, halt.", "Relieved. I stand relieved.",
                "I kept the gate for nine worlds. Do you know what I kept it from? From him.", "Open the gate, then. Let the poor man out.",
                "The guard has gone to its rest. Only one world is left, and both of them are waiting in it: the King, and the Night that he fed.")
            {
                KingGreets = "I opened the door. You could have told me. They all could have told me. NINE WORLDS, and nobody could tell me!",
                KingLeaves = "Then it was all for nothing. No. No! It will be for something. I will go in there myself, and I will take every light BACK.",
                KingGloats = "Now you are as quiet as my city."
            },
            new Chapter("The Longest Night",
                "The last world has no mornings. The Night has come here to eat, and it wears a name so that you can be afraid of it: Nyx. Edrath went in after her, alone.",
                new[]
                {
                    ("Elderstone", "\"He came through with an empty lamp and no army. He asked us the way, and he said please.\""),
                    ("Abyssal", "\"They fought for three days. Then it grew quiet, and she had a new knight, and he wore a crown.\""),
                    ("Jaws", "\"All nine worlds are still inside of her, and still burning. It only wants somebody to cut them out. The last witness saw where.\"")
                },
                "VitheosEnd", "The Last Witness", "I saw how it ends. It was very dark, so I may be wrong. Show me that I am wrong.", "Yes. Yes, that is how it starts.",
                "LITTLE LAMP. HE FED ME FOR SO LONG. WHAT HAVE YOU BROUGHT?", "She comes apart like smoke, and there is a man in the middle of it.",
                "The Night is open, and nine worlds pour out of it like sparks from a fire. Edrath's lamp is burning. He holds it up to you, smiles, and is gone. Somebody will have to keep it lit, and he seems to think that it will be you.")
            {
                KingGreets = "You should not have come. I cannot stop her hand, and it is holding mine. So do it properly.",
                KingLeaves = "There. Do you see it? There is a light in the window.",
                KingGloats = "One more. Always one more. I am so sorry."
            }
        };
    }
}
