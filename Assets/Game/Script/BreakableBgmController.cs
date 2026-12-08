using FMODUnity;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Owns temporary BGM instances started by breakable objects.</summary>
public static class BreakableBgmController
{
    private static FMOD.Studio.EventInstance replacementBgmInstance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void RegisterLifecycleCallbacks()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        Application.quitting -= StopReplacementBgm;
        Application.quitting += StopReplacementBgm;

        replacementBgmInstance = default;
    }

    public static bool TryPlayReplacement(EventReference eventReference, out string error)
    {
        error = null;
        if (eventReference.IsNull)
        {
            error = "BreakableObject has no replacement BGM event assigned.";
            return false;
        }

        FMOD.Studio.EventInstance nextInstance;
        try
        {
            nextInstance = RuntimeManager.CreateInstance(eventReference);
        }
        catch (EventNotFoundException)
        {
            error = $"BreakableObject could not find replacement BGM event: {eventReference}";
            return false;
        }

        if (!nextInstance.isValid())
        {
            error = $"BreakableObject could not create replacement BGM event: {eventReference}";
            return false;
        }

        FMOD.RESULT startResult = nextInstance.start();
        if (startResult != FMOD.RESULT.OK)
        {
            nextInstance.release();
            nextInstance.clearHandle();
            error = $"BreakableObject could not start replacement BGM: {startResult}";
            return false;
        }

        StopReplacementBgm();
        replacementBgmInstance = nextInstance;
        return true;
    }

    private static void OnSceneUnloaded(Scene _)
    {
        StopReplacementBgm();
    }

    public static void StopReplacementBgm()
    {
        if (!replacementBgmInstance.isValid())
        {
            replacementBgmInstance.clearHandle();
            return;
        }

        replacementBgmInstance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
        replacementBgmInstance.release();
        replacementBgmInstance.clearHandle();
    }
}
