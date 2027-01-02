namespace PentARA;

// The death messages and smell jokes that came with v0.5 "Chain Reaction". Every version adds two kinds (Onyx, 2026-12-22):
//   Version05  about what is new in it: leaks, dumped fuel, blasts and batteries
//   General05  about kittens and pentaborane, as always
// Whole sentences, one line on screen (about 95 characters). [a|b|c] becomes one of its choices, and every choice must fit every other one.
// How they are put together: ORIMod.MoreMessages.cs.
public partial class Mod
{
    private static readonly MessageBatch Version05 = new()
    {
        Leak = new[]
        {
            "{0} tried to plug the leak with a paw. It was a big leak.",
            "{0} heard a hiss, and hissed back.",
            "{0} found the leak. The leak found {0} first.",
            "{0} called it condensation. It was not condensation.",
            "{0} ran out of tape before the tank ran out of fuel.",
            "{0} thought the tank was just sweating.",
            "{0} put a bucket under the leak, and stayed to watch it fill up.",
            "{0} was told that a small drip is normal. This was not small.",
            "{0} took a shower. It was not a shower.",
            "{0} followed the drip to its source. The source had more.",
            "{0} chased the droplets. They were not a toy.",
            "{0} waited for somebody else to fix the leak.",
            "{0} put a paw in the puddle, then the paw in the mouth.",
            "{0} said \"it's only a small hole\".",
            "{0} stood under the dump valve. It was dumping day.",
            "{0} never thought the pilot would press the dump button.",
            "{0} tried to fix a leak with [tape|chewing gum|a paw|a sock|good intentions]. [It needed more.|The leak kept going.|So close.]",
            "{0} thought the spraying tank was [a water fountain|a milk bar|a free shower|a sprinkler]. [It was pentaborane.|An easy mistake, once.|The tank disagrees.]",
            "{0} found [a hole|a drip|a crack|a wet patch] in the tank and [licked it|sat under it|put an ear to it|named it]. [It got worse.|The tape was right there.|The tank won.]",
            "{0} needed [eight more seconds|a roll of tape|one more paw|a smaller hole] to seal the leak. [There was no time.|The leak had other plans.|Next time, perhaps.]",
        },
        Blast = new[]
        {
            "{0} counted to three. The rocket counted to two.",
            "{0} thought the countdown was only a suggestion.",
            "{0} hid behind the second rocket. It was a chain reaction.",
            "{0} asked if one rocket could set off another. It could.",
            "{0} parked the rockets close together to save on walking.",
            "{0} wanted some wind in their fur. All of it came at once.",
            "{0} found out that sound can push.",
            "{0} stood at a safe distance. For a smaller rocket.",
            "{0} jumped at the bang. The bang jumped further.",
            "{0} heard the boom. That was the good part.",
            "{0} watched the explosion from [the front row|behind a small rock|a folding chair|inside the safety line]. [It was not far enough.|The view was great.|Further back is also nice.]",
            "{0} tried to [outrun|hug|shout at|bat away] a shock wave. [The shock wave won.|It was faster.|It did not notice.]",
            "The [first|second|third|eighth] explosion missed {0}. [The next one did not.|There was one more.|It was a long row of rockets.]",
            "{0} was [launched|moved|promoted to flight crew|sent on a trip] by the blast. [The landing was rough.|It was a short flight.|No seat belt, either.]",
        },
        Exhaust = new[]
        {
            "{0} thought the battery was flat. It had one start left.",
            "{0} plugged the engine back in.",
            "{0} chewed through the right cable, of the wrong engine.",
        },
        LeakSmells = new[]
        {
            "{0} smells sour milk near the tank. [Something is dripping.|That hiss is not a snake.|Fetch the tape.]",
            "{0} follows a sour smell to a [small hole|wet patch|hissing pipe]. [Do not put a paw on it.|Found it. Now step back.|Tape first, sniff later.]",
            "{0} smells milk and hears hissing. [That is a leak.|There is no other cat here.|Neither is good.]",
            "{0} says the tank smells worse than yesterday. [It is leaking.|There is less in it, too.|Yesterday it had no hole.]",
            "{0} smells milk, and finds [a roll of tape|a wet wrench|an empty bucket]. [Somebody left in a hurry.|Somebody gave up.|Take the hint.]",
            "{0} smells sour rain. [It is not raining.|Do not stand under it.|It comes from the tank.]",
        },
    };

    private static readonly MessageBatch General05 = new()
    {
        Any = new[]
        {
            "{0} knocked the fuel tank off the table.",
            "{0} believed that green means go.",
            "{0} was last seen walking towards the sparkles.",
            "{0} filed a complaint about the smell. It was a short one.",
            "{0} pressed the button that said \"do not press\".",
            "{0} is survived by a very sorry engineer.",
            "{0} got the hiccups. That was the first sign.",
            "{0} felt sleepy, and picked a bad place to curl up.",
            "{0} met the Green Dragon. The dragon was not tame.",
            "{0} slow blinked at the gas. It did not blink back.",
            "{0} let the gas out of the bag.",
            "The cat got {0}'s tongue. Pentaborane got the rest.",
            "{0} had the zoomies, in the wrong direction.",
            "{0} sat on the gas alarm, because it was warm.",
            "{0} asked \"what's that smell?\" and went to find out.",
            "{0} was go. The air was no-go.",
            "{0} experienced an anomaly.",
            "{0} used life number nine as if it were number one.",
            "{0} was told to stay upwind. Nobody had told the wind.",
            "{0} [poked|sniffed|sat on|licked|meowed at] the [fuel valve|dump button|fuel pipe|big green tank]. [The fuel won.|It was not a toy.|It was not impressed.]",
            "The [flight surgeon|ground crew|coroner|insurance company] says {0} was [too curious|too close|too slow|too green]. [Case closed.|No further questions.|The fuel has no comment.]",
            "{0} got [the hiccups|very sleepy|a green nose|the wobbles], and then [nothing at all|a long silence|the bad news]. [It was the boron.|A textbook case.|The manual did say so.]",
            "{0} tried to [befriend|chase|tame|outstare] the Green Dragon. [It bites.|It is a fuel, not a pet.|The dragon won.]",
            "{0} left [a warm chair|a chewed pen|an empty bowl|an unfinished nap] behind. [Nobody dares to touch it.|It will be missed.|Somebody has already taken it.]",
            "Fuel: [go|green|leaking]. Weather: [go|fine|windy]. {0}: [gone|no longer go|not answering].",
            "{0} was [two steps|one nap|half a sniff|one whisker] away from safety. [So close.|It does not count.|The gas was closer.]",
        },
        Exhaust = new[]
        {
            "{0} sat in the one sunny spot. It was not the sun.",
            "{0} heard purring, and cuddled up to it. It was an engine.",
            "{0} brought the rocket a gift, and laid it under the nozzle.",
            "{0} watched the countdown from below.",
            "{0} thought the engine was [purring|a heater|switched off|a very big candle]. [It was running.|The engine did not correct them.|An easy mistake, once.]",
        },
        Cloud = new[]
        {
            "{0} thought it was just a green morning.",
            "{0} tried to fan the cloud away with a tail.",
            "{0} chattered at the cloud as if it were a bird.",
            "{0} went in to look for the way out.",
            "{0} entered the cloud [tail first|at full speed|half asleep|to fetch a toy]. [The cloud closed behind them.|It was larger inside.|It did not end well.]",
        },
        Ground = new[]
        {
            "{0} went to see how deep the crater was. Deep enough.",
            "{0} kneaded the ground until it was soft. It was still poisonous.",
            "{0} sat in the crater, because it was round.",
        },
        Fire = new[]
        {
            "{0} saw a light at the end of the tunnel. There was no tunnel.",
            "{0} tried to bury the fire. That works on other things.",
            "{0} took part in a rapid unscheduled disassembly.",
            "{0} was standing where the rocket used to be.",
            "{0} went to [poke|smell|warm up at|hiss at] the fireball. [It was quicker.|It did not mind.|It had more lives.]",
        },
        FuelSmells = new[]
        {
            "{0} checks the [snack box|lunch box|milk carton]. That is not it. [It is the rocket.|It is worse.|Look behind you.]",
            "{0} smells [blue cheese|old yoghurt|a forgotten lunch]. [Nobody brought any.|That is the fuel.|The rocket did it.]",
            "{0} smells the air with an open mouth. [Close it.|Not this air, please.|That is fuel.]",
            "{0} looks at the milk, then at the rocket. [It is the rocket.|The milk looks innocent.|Both look guilty.]",
            "{0} has the hiccups, and smells milk. [Both come from the fuel.|That is not a good pair.|Time to go.]",
            "{0} smells something off. [It is not the tuna.|Nobody owns up.|It is the big tank.]",
            "{0} smells the tank through a closed helmet. [Check the seal.|That should not be possible.|Impressive nose. Now leave.]",
            "{0} smells sour milk, and blames the [dog|cook|captain]. [There is no such thing on board.|It was the rocket.|Nobody believes it.]",
            "{0} smells milk, and feels sleepy. [That is not bedtime.|Do not lie down.|Stand up. Walk. Now.]",
        },
        ExhaustSmells = new[]
        {
            "{0} smells [burnt toast|burnt popcorn|a burnt pan]. [Nobody is cooking.|That is the engine.|Step away from the kitchen.]",
            "{0} smells like a campfire now. [A green one.|It will not wash out.|There was no camp.]",
            "{0} smells [hot metal|hot dust|singed fur]. [Stand further back.|It is still running.|That flame is not a heater.]",
            "{0} smells the launch before hearing it. [Too close, then.|That is the wrong order.|Start walking.]",
        },
        GroundSmells = new[]
        {
            "{0} paws at the ground, and smells milk. [Stop pawing.|It goes deeper.|Do not dig.]",
            "{0} smells that somebody spilled something here. [It was the rocket.|It was all of the rocket.|Mind the green bits.]",
        },
    };
}
