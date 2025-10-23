using UnityEngine;
using System.Collections.Generic;
public class SlicerHistory : MonoBehaviour
{
    public OpacityUIManager opacityUIManager; // Reference to the OpacityUIManager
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
        if (original.GetComponent<DisabledBySlice>() == null)
            original.AddComponent<DisabledBySlice>();
    }

    // Undo the last slice operation
    public void UndoLastSlice()
    {
        if (history.Count == 0)
        {
            Debug.Log("No slice history to undo.");
            ToastNotificationController.Instance?.ShowToast("No slices to undo.", 2f);
            return;
        }

        var lastRecord = history.Last.Value;

        // Destroy the sliced hulls
        if (lastRecord.slicedObject1 != null) { 
            opacityUIManager.DeleteSubRow(lastRecord.slicedObject1.transform, lastRecord.slicedObject1.GetComponent<CTRowHolder>().uiSubMenu.transform);
            Destroy(lastRecord.slicedObject1);
        }
        if (lastRecord.slicedObject2 != null) {
            opacityUIManager.DeleteSubRow(lastRecord.slicedObject2.transform, lastRecord.slicedObject2.GetComponent<CTRowHolder>().uiSubMenu.transform);
            Destroy(lastRecord.slicedObject2);
        }
        // Reactivate the original object
        if (lastRecord.originalObject != null)
        {
            var marker = lastRecord.originalObject.GetComponent<DisabledBySlice>();
            if (marker != null)
                Destroy(marker); // Remove marker so opacity works again
                
            // Re-add subrow if it was a sub-object that was sliced (not original) as its subrow was deleted on slicing as we dont make subrows of subrows
            if (lastRecord.originalObject.GetComponent<CTRowHolder>().isOriginalObject == false)
            {
                opacityUIManager.CreateSubRow(lastRecord.originalObject.transform, lastRecord.originalObject.GetComponent<CTRowHolder>().uiSubMenu.transform);
            }
            lastRecord.originalObject.SetActive(true);
        }


        history.RemoveLast();
        ToastNotificationController.Instance?.ShowToast("Slice undone.", 2f);
    }


}
