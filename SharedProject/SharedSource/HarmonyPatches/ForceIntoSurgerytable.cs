using FarseerPhysics;
using Barotrauma.Items.Components;
using Neurotrauma;

public static class NTSurgeryTable
{
    private const int NormalHeartrate = 60;
    private const int MaxTachycardiaHeartrate = 180;
    private const int MaxFibrillationHeartrate = 300;

    private static readonly Random random = new Random();

    // Pulls the Heartrate of a character
    private static float GetHeartrate(Character character)
    {
        // Heartrate is 0 if not human or dead
        if (character == null || character.CharacterHealth == null || character.IsDead)
        {
            return 0;
        }

        float Heartrate = NormalHeartrate;

        // Heartrate is 0 if in Cardiac Arrest
        var cardiacarrest = character.CharacterHealth.GetAffliction("cardiacarrest");
        if (cardiacarrest != null && cardiacarrest.Strength >= 0.5f)
        {
            return 0;
        }

        // Adjust based on fibrillation status
        var IncreasedHeartrate = character.CharacterHealth.GetAffliction("increasedheartrate");
        var Fibrillation = character.CharacterHealth.GetAffliction("fibrillation");

        if (Fibrillation != null)
        {
            Heartrate = Single.Lerp(MaxTachycardiaHeartrate, MaxFibrillationHeartrate, Fibrillation.Strength / 100f * (1 + (float)random.NextDouble() * 0.5f));
        }
        else if (IncreasedHeartrate != null)
        {
            Heartrate = Single.Lerp(NormalHeartrate, MaxTachycardiaHeartrate, IncreasedHeartrate.Strength / 100f);
        }

        return Heartrate;
    }

    // Gets Acidosis / Alkalosis value
    private static float GetPH(Character character)
    {
        if (character == null || character.CharacterHealth == null)
        {
            return 0;
        }

        float Acidosis = HF.GetAfflictionStrength(character, "acidosis", 0);
        float Alkalosis = HF.GetAfflictionStrength(character, "alkalosis", 0);

        return Alkalosis - Acidosis;
    }

    public static object? OnSurgeryTableUpdate(params object[] args)
    {
        var Effect = args[0];
        var DeltaTime = args[1];
        var Item = args[2] as Barotrauma.Item;
        var Targets = args[3] as List<ISerializableEntity>;
        var Position = args[4];

        // Fetch controller component
        var ControllerComponent = Item!.GetComponent<Controller>();

        if (ControllerComponent == null)
        {
            Item.SendSignal("0", "state_out");
            return null;
        }

        // Check if anyone is laying on the table
        var Target = ControllerComponent.User;

        // If no one on the table, find the character with the least vitality in the targets
        if (Target == null || !Target.IsHuman)
        {
            float minVitality = 999f;

            if (Targets != null)
            {
                foreach (var t in Targets)
                {
                    if (t is Character { Name: not null, IsHuman: true } character
                        && character.Vitality < minVitality)
                    {
                        minVitality = character.Vitality;
                        Target = character;
                    }
                }
            }
        }

        // No target found
        if (Target == null || !Target.IsHuman)
        {
            Item.SendSignal("0", "state_out");
            return null;
        }

        // Send signals:
        // Is there a character to check right now?
        Item.SendSignal("1", "state_out");

        // Is currently alive?
        Item.SendSignal(Target.IsDead ? "0" : "1", "alive_out");

        // Is currently unconscious?
        Item.SendSignal(Target.IsDead || HF.HasAffliction(Target, "unconsciousness", 0.1f) ? "0" : "1", "conscious_out");

        // What is the character name?
        Item.SendSignal(Target.Name, "name_out");

        // What is the character's vitality?
        Item.SendSignal(MathF.Round(Target.Vitality).ToString(), "vitality_out");

        // What is the character's blood pressure?
        Item.SendSignal(Target.IsDead ? "0" : MathF.Round(HF.GetAfflictionStrength(Target, "bloodpressure", 100)).ToString(), "bloodpressure_out");

        // What is their current blood 02 level?
        Item.SendSignal(MathF.Round(100 - HF.GetAfflictionStrength(Target, "hypoxemia", 0)).ToString(), "bloodoxygen_out");

        // What is their current amount of Neurotrauma?
        Item.SendSignal(MathF.Round(HF.GetAfflictionStrength(Target, "neurotrauma", 0)).ToString(), "neurotrauma_out");

        // What is their current amount of VANILLA organ damage?
        Item.SendSignal(MathF.Round(HF.GetAfflictionStrength(Target, "organdamage", 0)).ToString(), "organdamage_out");

        // What is their current heartrate?
        Item.SendSignal(MathF.Round(GetHeartrate(Target)).ToString(), "heartrate_out");

        // Determine breathing rate
        int BreathingRate = random.Next(15, 19);
        // Not breathing if dead
        if (HF.HasAffliction(Target, "respiratoryarrest") || Target.IsDead)
        {
            BreathingRate = 0;
        }
        else if (HF.HasAffliction(Target, "hyperventilation"))
        {
            BreathingRate += random.Next(6, 9);
        }
        else if (HF.HasAffliction(Target, "hypoventilation"))
        {
            BreathingRate -= random.Next(6, 9);
        }

        // What is their current breathing rate?
        Item.SendSignal(BreathingRate.ToString(), "breathingrate_out");

        // Are they in surgery?
        Item.SendSignal(HF.BoolToNum(HF.HasAffliction(Target, "surgeryincision")).ToString(), "insurgery_out");

        // If dead, what was the cause of death?
        if (Target.IsDead && Target.CauseOfDeath != null)
        {
            Item.SendSignal(HF.CauseOfDeathToString(Target.CauseOfDeath), "causeofdeath_out");
        }

        // What is their Alkalosis/Acidosis value right now?
        Item.SendSignal(MathF.Round(GetPH(Target)).ToString(), "bloodph_out");

        return null;
    }
    

    public static class SurgeryTableControllerOverride
    {
        private static bool IsSurgeryTable;

        // For any controller, an update loop runs (so also for Deconstructors and whatnot). Check if in this specific update we're looking at a Surgery Table.
        public static void Prefix_Update(Controller __instance) => IsSurgeryTable = __instance.Item.Prefab.Identifier == "operatingtable";

        // Reset post-update so we dont fuck things up long term.
        public static void Postfix_Update(Controller __instance)
        {
            if (IsSurgeryTable && NeedsPose(__instance))
            {
                TablesToPose.Add(__instance);
            }

            IsSurgeryTable = false;
        }

        // Tables with a patient that can't hold the laying pose on their own.
        // Don't check the patient's SelectedItem: the game clears it every frame while they're incapacitated, only Table.User is kept.
        private static readonly HashSet<Controller> TablesToPose = new HashSet<Controller>();

        private static bool NeedsPose(Controller Table) =>
            Table.User is { Removed: false, Enabled: true, CanMove: false }
            && !Table.Item.Removed
            && Table.Item.ParentInventory == null
            && Table.teleportTransition >= 1f;

        // The game resets the limbs of incapacitated characters in UpdateAnimAll, which runs after the Controller has posed them.
        // Redo the pose afterwards (just before the physics step), otherwise unconscious patients hang limp from the table.
        public static void Postfix_UpdateAnimAll()
        {
            if (TablesToPose.Count == 0) return;

            TablesToPose.RemoveWhere(Table => !NeedsPose(Table));

            foreach (Controller Table in TablesToPose)
            {
                ApplyLayingPose(Table);
            }
        }

        private static void ApplyLayingPose(Controller Table)
        {
            Character Patient = Table.User;
            AnimController Anim = Patient.AnimController;
            Limb MainLimb = Anim.MainLimb;

            if (MainLimb == null || Anim.Frozen || Anim.SimplePhysicsEnabled) return;

            FaceTableDirection(Table, Anim);

            Vector2 TableCorner = new Vector2(Table.Item.WorldRect.X, Table.Item.WorldRect.Y);

            // The Controller keeps moving the main limb to the center of the table, so first move the whole body back to where it should lay.
            foreach (var LimbPosition in Table.LimbPositions)
            {
                if (LimbPosition.LimbType != MainLimb.type) continue;

                Vector2 Offset = ConvertUnits.ToSimUnits(TableCorner + LimbPosition.Position * Table.Item.Scale - MainLimb.WorldPosition);

                // Not actually at the table (yet)
                if (!MathUtils.IsValid(Offset) || Offset.LengthSquared() > 9f) return;

                foreach (Limb BodyLimb in Anim.Limbs)
                {
                    if (BodyLimb.Removed || BodyLimb.IsSevered) continue;
                    BodyLimb.body.SetTransformIgnoreContacts(BodyLimb.SimPosition + Offset, BodyLimb.Rotation);
                }

                Anim.Collider.SetTransformIgnoreContacts(Anim.Collider.SimPosition + Offset, Anim.Collider.Rotation);
                break;
            }

            // Then pull every limb to its position, same as the Controller does for conscious characters.
            foreach (var LimbPosition in Table.LimbPositions)
            {
                Limb BodyLimb = Anim.GetLimb(LimbPosition.LimbType);

                if (BodyLimb == null || BodyLimb.Removed || BodyLimb.IsSevered || !BodyLimb.body.Enabled) continue;

                Vector2 Offset = TableCorner + LimbPosition.Position * Table.Item.Scale - BodyLimb.WorldPosition;

                BodyLimb.PullJointEnabled = true;
                BodyLimb.PullJointWorldAnchorB = BodyLimb.SimPosition + ConvertUnits.ToSimUnits(Offset);
            }
        }

        // The game only turns characters that can move, so without this unconscious patients may end up laying face down.
        private static void FaceTableDirection(Controller Table, AnimController Anim)
        {
            if (Table.Direction == Direction.None || Anim.Direction == Table.Direction) return;

            // Flip() also mirrors the rotation of some limbs, which is meant for standing characters. Keep the limbs where they are.
            var LimbTransforms = Anim.Limbs
                .Where(BodyLimb => !BodyLimb.Removed && !BodyLimb.IsSevered)
                .Select(BodyLimb => (BodyLimb, BodyLimb.SimPosition, BodyLimb.Rotation))
                .ToList();

            Anim.Flip();

            foreach (var (BodyLimb, Position, Rotation) in LimbTransforms)
            {
                BodyLimb.body.SetTransformIgnoreContacts(Position, Rotation);
            }
        }

        // Is the character in question on a Surgery Table?
        private static bool IsOnSurgeryTable(Character Character) => Character != null && Item.ItemList.Any(Item => Item.Prefab.Identifier == "operatingtable" && Item.GetComponent<Controller>()?.User == Character);

        public static bool Prefix_SetSelectedCharacter(Character __instance, Character value)
        {
            // Who we grabbing?
            var SelectedCharacter = __instance.SelectedCharacter;

            // Prevent deselection if a surgery table is updating and the current target is on a surgery table (returning false prevents the original SelectedCharacter setter from fucking it up).
            return !(IsSurgeryTable && value == null && IsOnSurgeryTable(SelectedCharacter));
        }
    }
}