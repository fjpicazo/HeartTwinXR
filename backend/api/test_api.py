import requests
import time
import json
from pathlib import Path

API_BASE = "http://localhost:8000"

def test_api():
    
    print(" Testing Medical Imaging API")
    print("=" * 50)
    
    # Test 1: Check if API is running
    print("1. Checking API status...")
    try:
        response = requests.get(f"{API_BASE}/")
        print(f"✅ API is running: {response.json()}")
    except Exception as e:
        print(f"❌ API not accessible: {e}")
        return
    
    # Test 2: Create a mock NII.gz file for testing
    print("\n2. Creating mock NII.gz file...")
    mock_file = create_mock_nii_file()
    print(f"✅ Mock file created: {mock_file}")
    
    # Test 3: Upload file
    print("\n3. Uploading scan...")
    try:
        with open(mock_file, 'rb') as f:
            files = {'file': (mock_file.name, f, 'application/gzip')}
            response = requests.post(f"{API_BASE}/upload-scan", files=files)
        
        if response.status_code == 200:
            upload_result = response.json()
            job_id = upload_result['job_id']
            print(f"✅ Upload successful! Job ID: {job_id}")
            print(f"   File size: {upload_result['file_size']} bytes")
        else:
            print(f"❌ Upload failed: {response.status_code} - {response.text}")
            return
    except Exception as e:
        print(f"❌ Upload error: {e}")
        return
    
    # Test 4: Monitor processing
    print(f"\n4. Monitoring job {job_id}...")
    max_wait = 60  # seconds
    start_time = time.time()
    
    while time.time() - start_time < max_wait:
        try:
            response = requests.get(f"{API_BASE}/status/{job_id}")
            if response.status_code == 200:
                status = response.json()
                print(f"   Status: {status['status']} - {status['message']} ({status['progress']}%)")
                
                if status['status'] == 'completed':
                    print("✅ Processing completed!")
                    break
                elif status['status'] == 'failed':
                    print(f"❌ Processing failed: {status['message']}")
                    return
                    
                time.sleep(2)
            else:
                print(f"❌ Status check failed: {response.status_code}")
                return
        except Exception as e:
            print(f"❌ Status check error: {e}")
            return
    else:
        print(" Processing timeout")
        return
    
    # Test 5: Download result
    print(f"\n5. Downloading result...")
    try:
        response = requests.get(f"{API_BASE}/download/{job_id}")
        if response.status_code == 200:
            result_file = Path(f"downloaded_{job_id}_mesh.obj")
            with open(result_file, 'wb') as f:
                f.write(response.content)
            print(f"✅ Result downloaded: {result_file}")
            print(f"   File size: {len(response.content)} bytes")
        else:
            print(f"❌ Download failed: {response.status_code} - {response.text}")
    except Exception as e:
        print(f"❌ Download error: {e}")
    
    # Test 6: List all jobs
    print(f"\n6. Listing all jobs...")
    try:
        response = requests.get(f"{API_BASE}/jobs")
        if response.status_code == 200:
            jobs = response.json()['jobs']
            print(f"✅ Found {len(jobs)} job(s):")
            for job in jobs[:3]:  # Show first 3
                print(f"   - {job['job_id']}: {job['status']} ({job['progress']}%)")
        else:
            print(f"❌ Jobs list failed: {response.status_code}")
    except Exception as e:
        print(f"❌ Jobs list error: {e}")
    
    print("\n" + "=" * 50)
    print(" API test completed!")

def create_mock_nii_file() -> Path:
    """Create a mock NII.gz file for testing"""
    import numpy as np
    import nibabel as nib
    import gzip
    
    # Create mock 3D volume data
    data = np.random.randint(0, 1000, (64, 64, 32), dtype=np.int16)
    
    # Create NII image
    affine = np.eye(4)
    nii_img = nib.Nifti1Image(data, affine)
    
    # Save as .nii.gz
    mock_file = Path("test_scan.nii.gz")
    nib.save(nii_img, str(mock_file))
    
    return mock_file

def test_unity_integration():
    """Test endpoints specifically for Unity integration"""
    print("\n Testing Unity Integration Endpoints")
    print("=" * 50)
    
    # These are the key endpoints Unity will use:
    endpoints = [
        ("GET", "/", "Health check"),
        ("GET", "/jobs", "List jobs for UI"),
    ]
    
    for method, endpoint, description in endpoints:
        try:
            if method == "GET":
                response = requests.get(f"{API_BASE}{endpoint}")
            
            if response.status_code == 200:
                print(f"✅ {description}: {endpoint}")
            else:
                print(f"❌ {description}: {endpoint} - {response.status_code}")
        except Exception as e:
            print(f"❌ {description}: {endpoint} - {e}")

if __name__ == "__main__":
    print("Starting API tests...")
    print("Make sure the API is running with: python main.py")
    print()
    
    # Wait a moment for user to start the API if needed
    input("Press Enter when the API is running...")
    
    test_api()
    test_unity_integration()