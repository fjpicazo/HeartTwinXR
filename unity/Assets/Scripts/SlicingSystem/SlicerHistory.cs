using UnityEngine;
using System.Collections.Generic;
public class SlicerHistory : MonoBehaviour
{
    public int maxHistory = 5; // Maximum number of records to keep
    private LinkedList<SliceRecord> history = new LinkedList<SliceRecord>();
    
    // Record structure to hold original and sliced objects
    private class SliceRecord
    {
        public GameObject originalObject;
        public GameObject slicedObject1;
        public GameObject slicedObject2;
    }

    // Add a new slice record to the history
    public void AddRecord(GameObject original, GameObject sliced1, GameObject sliced2)
    {
        history.AddLast(new SliceRecord { originalObject = original, slicedObject1 = sliced1, slicedObject2 = sliced2 });

        // Remove oldest record if we exceed maxHistory
        if (history.Count > maxHistory)
        {
            history.RemoveFirst();
        }
    }

    // Undo the last slice operation
    public void UndoLastSlice()
    {
        if (history.Count == 0)
        {
            Debug.Log("No slice history to undo.");
            return;
        }

        var lastRecord = history.Last.Value;

        // Destroy the sliced hulls
        if (lastRecord.slicedObject1 != null)
            Destroy(lastRecord.slicedObject1);
        if (lastRecord.slicedObject2 != null)
            Destroy(lastRecord.slicedObject2);

        // Reactivate the original object
        if (lastRecord.originalObject != null)
            lastRecord.originalObject.SetActive(true);

        history.RemoveLast();
    }


}
